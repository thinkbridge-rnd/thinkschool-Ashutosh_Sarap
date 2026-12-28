using FluentAssertions;
using QuotesApi.BackgroundJobs;

namespace Quotes.Tests.Unit.BackgroundJobs;

public class QuoteJobQueueTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    private static async Task<QuoteCreatedJob> ReadOneAsync(QuoteJobQueue queue)
    {
        await foreach (var job in queue.ReadAllAsync(CancellationToken.None))
        {
            return job;
        }

        throw new InvalidOperationException("The queue ended.");
    }

    [Fact]
    public async Task EnqueueAsync_QueueFull_WaitsUntilAJobIsRead()
    {
        var queue = new QuoteJobQueue(capacity: 1);
        await queue.EnqueueAsync(new QuoteCreatedJob(1), CancellationToken.None);

        var waiting = queue.EnqueueAsync(new QuoteCreatedJob(2), CancellationToken.None).AsTask();

        waiting.IsCompleted.Should().BeFalse();
        queue.Count.Should().Be(1);

        (await ReadOneAsync(queue)).QuoteId.Should().Be(1);
        await waiting.WaitAsync(Timeout);
        (await ReadOneAsync(queue)).QuoteId.Should().Be(2);
    }

    [Fact]
    public async Task EnqueueAsync_CancelledWhileFull_ThrowsAndDoesNotAddTheJob()
    {
        var queue = new QuoteJobQueue(capacity: 1);
        await queue.EnqueueAsync(new QuoteCreatedJob(1), CancellationToken.None);
        using var cancellation = new CancellationTokenSource();

        var waiting = queue.EnqueueAsync(new QuoteCreatedJob(2), cancellation.Token).AsTask();
        await cancellation.CancelAsync();

        await waiting.Invoking(task => task.WaitAsync(Timeout))
            .Should().ThrowAsync<OperationCanceledException>();
        queue.Count.Should().Be(1);
    }

    [Fact]
    public async Task EnqueueAsync_ManyConcurrentProducers_LosesAndDuplicatesNothing()
    {
        const int jobCount = 1000;
        var queue = new QuoteJobQueue(capacity: 10);
        var producers = Parallel.ForEachAsync(
            Enumerable.Range(1, jobCount),
            new ParallelOptions { MaxDegreeOfParallelism = 16 },
            (id, cancellationToken) => queue.EnqueueAsync(new QuoteCreatedJob(id), cancellationToken));

        using var cancellation = new CancellationTokenSource(Timeout);
        var received = new List<int>();
        await foreach (var job in queue.ReadAllAsync(cancellation.Token))
        {
            received.Add(job.QuoteId);
            if (received.Count == jobCount)
            {
                break;
            }
        }

        await producers.WaitAsync(Timeout);
        received.Should().BeEquivalentTo(Enumerable.Range(1, jobCount));
    }
}
