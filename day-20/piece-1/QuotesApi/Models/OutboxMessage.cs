namespace QuotesApi.Models;

//An event waiting to be published, saved in the same transaction as the change it describes.
//Id is the event's own MessageId, so every publish attempt carries the same id.
public class OutboxMessage(Guid id, string eventType, string payload, DateTimeOffset createdAt)
{
    public const int EventTypeMaxLength = 100;

    public Guid Id { get; private set; } = id;

    public string EventType { get; private set; } = eventType;

    //The event as JSON
    public string Payload { get; private set; } = payload;

    public DateTimeOffset CreatedAt { get; private set; } = createdAt;

    //Null until the event has been published
    public DateTimeOffset? ProcessedAt { get; private set; }

    public void MarkProcessed(DateTimeOffset processedAt) => ProcessedAt = processedAt;
}
