namespace QuotesApi.Messaging;

//The message contract on the quote-events topic. MessageId identifies the event, not the delivery:
//a redelivered or re-sent copy keeps the same id, which is what makes deduplication possible.
public sealed record QuoteCreatedEvent(
    Guid MessageId,
    int QuoteId,
    string Author,
    DateTimeOffset CreatedAt);
