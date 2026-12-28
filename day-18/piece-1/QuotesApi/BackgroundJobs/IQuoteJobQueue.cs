namespace QuotesApi.BackgroundJobs;

public interface IQuoteJobQueue
{
    //Jobs waiting to be picked up (not the one being processed)
    int Count { get; }

    //Waits asynchronously while the queue is full (backpressure)
    ValueTask EnqueueAsync(QuoteCreatedJob job, CancellationToken cancellationToken);

    //Waits asynchronously while the queue is empty; ends only by cancellation
    IAsyncEnumerable<QuoteCreatedJob> ReadAllAsync(CancellationToken cancellationToken);
}
