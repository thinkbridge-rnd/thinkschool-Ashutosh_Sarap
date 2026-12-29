using System.Text.Json;
using Azure.Messaging.ServiceBus;
using Microsoft.Extensions.Options;

namespace QuotesApi.Messaging;

//Singleton: the sender keeps one AMQP link open and is safe to share between requests
public sealed class QuoteEventPublisher(
    ServiceBusClient client,
    IOptions<ServiceBusOptions> options,
    ILogger<QuoteEventPublisher> logger) : IQuoteEventPublisher, IAsyncDisposable
{
    private readonly ServiceBusSender _sender = client.CreateSender(options.Value.TopicName);

    public async Task PublishAsync(QuoteCreatedEvent quoteEvent, CancellationToken cancellationToken)
    {
        var message = new ServiceBusMessage(
            BinaryData.FromObjectAsJson(quoteEvent, JsonSerializerOptions.Web))
        {
            MessageId = quoteEvent.MessageId.ToString(),
            Subject = nameof(QuoteCreatedEvent),
            ContentType = "application/json"
        };

        try
        {
            await _sender.SendMessageAsync(message, cancellationToken);
        }
        catch (Exception exception)
        {
            logger.LogError(
                exception,
                "Failed to publish message {MessageId} for quote {QuoteId}",
                quoteEvent.MessageId,
                quoteEvent.QuoteId);
            throw;
        }

        logger.LogInformation(
            "Published message {MessageId} for quote {QuoteId}",
            quoteEvent.MessageId,
            quoteEvent.QuoteId);
    }

    public ValueTask DisposeAsync() => _sender.DisposeAsync();
}
