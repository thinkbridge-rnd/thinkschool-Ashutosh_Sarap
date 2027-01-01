using System.Text.Json;
using Azure.Messaging.ServiceBus;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using QuotesApi.Messaging;

namespace Quotes.Tests.Unit.Messaging;

//Which settlement each outcome leads to. The receiver is a mock, so no broker is needed.
public class QuoteEventWorkerTests
{
    private static readonly QuoteCreatedEvent Event = new(Guid.NewGuid(), 42, "Ada", DateTimeOffset.UtcNow);

    private readonly ServiceBusReceiver _receiver = Substitute.For<ServiceBusReceiver>();
    private readonly FakeDeduplication _deduplication = new();
    private readonly ListLogger _logger = new();

    //The real worker with the simulated work replaced by the test's own
    private sealed class TestWorker(
        IServiceScopeFactory scopeFactory,
        ILogger logger,
        Func<QuoteCreatedEvent, CancellationToken, Task> work)
        : QuoteEventWorker(
            Substitute.For<ServiceBusClient>(),
            scopeFactory,
            Options.Create(new ServiceBusOptions()),
            "email-subscription",
            logger)
    {
        protected override Task HandleAsync(QuoteCreatedEvent quoteEvent, CancellationToken cancellationToken) =>
            work(quoteEvent, cancellationToken);
    }

    private sealed class FakeDeduplication : IMessageDeduplicationService
    {
        public bool IsDuplicate { get; set; }

        public async Task<bool> ProcessOnceAsync(
            string subscriptionName,
            Guid messageId,
            Func<CancellationToken, Task> operation,
            CancellationToken cancellationToken)
        {
            if (IsDuplicate)
            {
                return false;
            }

            await operation(cancellationToken);
            return true;
        }
    }

    private sealed class ListLogger : ILogger
    {
        public List<string> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter) =>
            Messages.Add(formatter(state, exception));
    }

    private Task ProcessAsync(
        Func<QuoteCreatedEvent, CancellationToken, Task> work,
        string? body = null,
        CancellationToken cancellationToken = default)
    {
        var services = new ServiceCollection()
            .AddScoped<IMessageDeduplicationService>(_ => _deduplication)
            .BuildServiceProvider();
        var message = ServiceBusModelFactory.ServiceBusReceivedMessage(
            body: BinaryData.FromString(body ?? JsonSerializer.Serialize(Event, JsonSerializerOptions.Web)),
            messageId: Event.MessageId.ToString(),
            deliveryCount: 1);
        var worker = new TestWorker(services.GetRequiredService<IServiceScopeFactory>(), _logger, work);

        return worker.ProcessMessageAsync(new ProcessMessageEventArgs(message, _receiver, cancellationToken));
    }

    //Every settlement call made on the receiver, in order
    private IEnumerable<string> Settlements() => _receiver.ReceivedCalls().Select(c => c.GetMethodInfo().Name);

    [Fact]
    public async Task Success_CompletesOnlyAfterTheWorkIsDone()
    {
        await ProcessAsync((quoteEvent, _) =>
        {
            quoteEvent.Should().Be(Event);
            Settlements().Should().BeEmpty("the message must not be completed before the work succeeds");
            return Task.CompletedTask;
        });

        Settlements().Should().Equal(nameof(ServiceBusReceiver.CompleteMessageAsync));
        _logger.Messages.Should().Equal($"[TestWorker] Message {Event.MessageId} processed successfully.");
    }

    [Fact]
    public async Task Duplicate_CompletesWithoutDoingTheWork()
    {
        _deduplication.IsDuplicate = true;

        await ProcessAsync((_, _) => throw new InvalidOperationException("Must not run."));

        Settlements().Should().Equal(nameof(ServiceBusReceiver.CompleteMessageAsync));
        _logger.Messages.Should().Equal($"[TestWorker] Duplicate message {Event.MessageId} detected. Skipping.");
    }

    [Fact]
    public async Task WorkFails_AbandonsForRetry()
    {
        await ProcessAsync((_, _) => throw new TimeoutException("Try later."));

        Settlements().Should().Equal(nameof(ServiceBusReceiver.AbandonMessageAsync));
        _logger.Messages.Should().ContainSingle()
            .Which.Should().StartWith($"[TestWorker] Message {Event.MessageId} failed. Abandoning for retry.");
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("""{"messageId":"not-a-guid","quoteId":1,"author":"Ada","createdAt":"2026-01-15T09:30:00Z"}""")]
    [InlineData("""{"messageId":"6f9619ff-8b86-d011-b42d-00c04fc964ff","quoteId":0,"author":"Ada","createdAt":"2026-01-15T09:30:00Z"}""")]
    [InlineData("""{"messageId":"6f9619ff-8b86-d011-b42d-00c04fc964ff","quoteId":1,"createdAt":"2026-01-15T09:30:00Z"}""")]
    public async Task InvalidPayload_IsDeadLetteredImmediatelyWithAReason(string body)
    {
        await ProcessAsync((_, _) => throw new InvalidOperationException("Must not run."), body);

        Settlements().Should().Equal(nameof(ServiceBusReceiver.DeadLetterMessageAsync));
        await _receiver.Received(1).DeadLetterMessageAsync(
            Arg.Any<ServiceBusReceivedMessage>(),
            "Invalid payload",
            Arg.Is<string>(description => description.Contains(nameof(QuoteCreatedEvent))),
            Arg.Any<CancellationToken>());
        _logger.Messages.Should().Equal(
            $"[TestWorker] Message {Event.MessageId} dead-lettered. Reason: Invalid payload.");
    }

    [Fact]
    public async Task ShutdownDuringWork_CancelsItAndAbandonsWithATokenThatStillWorks()
    {
        using var stopping = new CancellationTokenSource();

        await ProcessAsync(
            async (_, cancellationToken) =>
            {
                await stopping.CancelAsync();
                await Task.Delay(Timeout.Infinite, cancellationToken);
            },
            cancellationToken: stopping.Token);

        Settlements().Should().Equal(nameof(ServiceBusReceiver.AbandonMessageAsync));
        await _receiver.Received(1).AbandonMessageAsync(
            Arg.Any<ServiceBusReceivedMessage>(),
            Arg.Any<IDictionary<string, object>>(),
            Arg.Is<CancellationToken>(token => !token.IsCancellationRequested));
    }

    //The work is committed at that point, so abandoning would be wrong; redelivery is deduplicated
    [Fact]
    public async Task CompletingFails_DoesNotAbandon()
    {
        _receiver.CompleteMessageAsync(Arg.Any<ServiceBusReceivedMessage>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new ServiceBusException("lock lost", ServiceBusFailureReason.MessageLockLost));

        await this.Invoking(t => t.ProcessAsync((_, _) => Task.CompletedTask))
            .Should().ThrowAsync<ServiceBusException>();

        Settlements().Should().Equal(nameof(ServiceBusReceiver.CompleteMessageAsync));
    }
}
