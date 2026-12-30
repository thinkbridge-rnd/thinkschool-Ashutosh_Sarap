namespace QuotesApi.Models;

//One row per message a subscription has finished processing
public class ProcessedMessage(string subscriptionName, Guid messageId, DateTimeOffset processedAt)
{
    //Azure's own limit for a subscription name
    public const int SubscriptionNameMaxLength = 50;

    public long Id { get; private set; }

    public string SubscriptionName { get; private set; } = subscriptionName;

    public Guid MessageId { get; private set; } = messageId;

    public DateTimeOffset ProcessedAt { get; private set; } = processedAt;
}
