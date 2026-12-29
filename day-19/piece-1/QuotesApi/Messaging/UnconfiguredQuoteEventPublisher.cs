namespace QuotesApi.Messaging;

//Used only in Development and Testing when no Service Bus namespace is configured, so the API still
//runs without Azure. In Azure a missing namespace stops the app at startup instead.
public sealed class UnconfiguredQuoteEventPublisher(
    ILogger<UnconfiguredQuoteEventPublisher> logger) : IQuoteEventPublisher
{
    public Task PublishAsync(QuoteCreatedEvent quoteEvent, CancellationToken cancellationToken)
    {
        logger.LogWarning(
            "Service Bus is not configured; message {MessageId} for quote {QuoteId} was NOT published",
            quoteEvent.MessageId,
            quoteEvent.QuoteId);

        return Task.CompletedTask;
    }
}
