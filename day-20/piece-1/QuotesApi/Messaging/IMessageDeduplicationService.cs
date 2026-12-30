namespace QuotesApi.Messaging;

public interface IMessageDeduplicationService
{
    //Runs the operation unless this subscription has already processed the message.
    //Returns false for a duplicate. If the operation throws, nothing is recorded and it can be retried.
    Task<bool> ProcessOnceAsync(
        string subscriptionName,
        Guid messageId,
        Func<CancellationToken, Task> operation,
        CancellationToken cancellationToken);
}
