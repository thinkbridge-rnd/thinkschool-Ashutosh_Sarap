namespace QuotesApi.Messaging;

public interface IQuoteEventPublisher
{
    //Throws when the event could not be published
    Task PublishAsync(QuoteCreatedEvent quoteEvent, CancellationToken cancellationToken);
}
