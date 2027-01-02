namespace QuotesApi.Messaging;

//Used only in Development and Testing when no Service Bus namespace is configured, so the API still
//runs without Azure. In Azure a missing namespace stops the app at startup instead.
//It throws, because returning normally would tell the caller that the event was published.
public sealed class UnconfiguredQuoteEventPublisher : IQuoteEventPublisher
{
    public Task PublishAsync(QuoteCreatedEvent quoteEvent, CancellationToken cancellationToken) =>
        Task.FromException(new InvalidOperationException(
            $"Service Bus is not configured; message {quoteEvent.MessageId} was not published."));
}
