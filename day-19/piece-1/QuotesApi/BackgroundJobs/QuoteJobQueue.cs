using System.Threading.Channels;

namespace QuotesApi.BackgroundJobs;

//In-memory queue between the requests (many producers) and QuoteJobWorker (one consumer).
//Channel<T> does all the locking and signalling. Jobs are lost when the process ends.
public sealed class QuoteJobQueue(int capacity) : IQuoteJobQueue
{
    private readonly Channel<QuoteCreatedJob> _channel = Channel.CreateBounded<QuoteCreatedJob>(
        new BoundedChannelOptions(capacity)
        {
            //Full: the writer waits. The other modes silently drop a job.
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true
        });

    public int Count => _channel.Reader.Count;

    public ValueTask EnqueueAsync(QuoteCreatedJob job, CancellationToken cancellationToken) =>
        _channel.Writer.WriteAsync(job, cancellationToken);

    public IAsyncEnumerable<QuoteCreatedJob> ReadAllAsync(CancellationToken cancellationToken) =>
        _channel.Reader.ReadAllAsync(cancellationToken);
}
