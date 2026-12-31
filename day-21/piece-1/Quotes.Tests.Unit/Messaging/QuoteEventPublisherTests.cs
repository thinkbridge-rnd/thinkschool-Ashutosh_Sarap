using System.Text.Json;
using Azure.Messaging.ServiceBus;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using QuotesApi.Messaging;

namespace Quotes.Tests.Unit.Messaging;

public class QuoteEventPublisherTests
{
    private static readonly QuoteCreatedEvent Event =
        new(Guid.NewGuid(), 42, "Ada", new DateTimeOffset(2026, 1, 15, 9, 30, 0, TimeSpan.Zero));

    private readonly ServiceBusClient _client = Substitute.For<ServiceBusClient>();
    private readonly ServiceBusSender _sender = Substitute.For<ServiceBusSender>();

    private QuoteEventPublisher CreatePublisher()
    {
        _client.CreateSender("quote-events").Returns(_sender);
        return new QuoteEventPublisher(
            _client,
            Options.Create(new ServiceBusOptions { TopicName = "quote-events" }),
            NullLogger<QuoteEventPublisher>.Instance);
    }

    [Fact]
    public async Task PublishAsync_SendsTheEventWithItsOwnMessageIdAndTheCallersToken()
    {
        ServiceBusMessage? sent = null;
        using var cancellation = new CancellationTokenSource();
        var publisher = CreatePublisher();
        await _sender.SendMessageAsync(Arg.Do<ServiceBusMessage>(m => sent = m), Arg.Any<CancellationToken>());

        await publisher.PublishAsync(Event, cancellation.Token);

        sent!.MessageId.Should().Be(Event.MessageId.ToString());
        sent.ContentType.Should().Be("application/json");
        sent.Body.ToObjectFromJson<QuoteCreatedEvent>(JsonSerializerOptions.Web).Should().Be(Event);
        await _sender.Received(1).SendMessageAsync(Arg.Any<ServiceBusMessage>(), cancellation.Token);
    }

    [Fact]
    public async Task PublishAsync_SeveralEvents_ReuseOneSender()
    {
        var publisher = CreatePublisher();

        await publisher.PublishAsync(Event, CancellationToken.None);
        await publisher.PublishAsync(Event with { MessageId = Guid.NewGuid() }, CancellationToken.None);

        _client.Received(1).CreateSender("quote-events");
    }

    [Fact]
    public async Task PublishAsync_SendFails_Throws()
    {
        var publisher = CreatePublisher();
        _sender.SendMessageAsync(Arg.Any<ServiceBusMessage>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new ServiceBusException("down", ServiceBusFailureReason.ServiceCommunicationProblem));

        await publisher.Invoking(p => p.PublishAsync(Event, CancellationToken.None))
            .Should().ThrowAsync<ServiceBusException>();
    }
}
