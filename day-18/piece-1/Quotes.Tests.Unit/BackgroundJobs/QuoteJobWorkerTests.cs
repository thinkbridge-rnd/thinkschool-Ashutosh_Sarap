using System.Diagnostics;
using System.Threading.Channels;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using QuotesApi.BackgroundJobs;

namespace Quotes.Tests.Unit.BackgroundJobs;

public class QuoteJobWorkerTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    //The real worker with the 10-second delay replaced by the test's own work
    private sealed class TestWorker(
        IQuoteJobQueue queue,
        Func<QuoteCreatedJob, CancellationToken, Task> work)
        : QuoteJobWorker(queue, NullLogger<QuoteJobWorker>.Instance)
    {
        protected override Task DoWorkAsync(QuoteCreatedJob job, CancellationToken cancellationToken) =>
            work(job, cancellationToken);
    }

    [Fact]
    public async Task JobFails_NextJobIsStillProcessed()
    {
        var queue = new QuoteJobQueue(capacity: 10);
        var secondJobDone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var worker = new TestWorker(queue, (job, _) =>
        {
            if (job.QuoteId == 1)
            {
                throw new InvalidOperationException("Job 1 fails.");
            }

            secondJobDone.SetResult();
            return Task.CompletedTask;
        });
        await queue.EnqueueAsync(new QuoteCreatedJob(1), CancellationToken.None);
        await queue.EnqueueAsync(new QuoteCreatedJob(2), CancellationToken.None);

        await worker.StartAsync(CancellationToken.None);

        await secondJobDone.Task.WaitAsync(Timeout);
        worker.ExecuteTask!.IsCompleted.Should().BeFalse("the worker keeps waiting for more jobs");
        await worker.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task SeveralJobs_AreProcessedOneAtATimeInOrder()
    {
        var queue = new QuoteJobQueue(capacity: 10);
        var finished = Channel.CreateUnbounded<int>();
        var running = 0;
        var maxRunning = 0;
        using var worker = new TestWorker(queue, async (job, cancellationToken) =>
        {
            maxRunning = Math.Max(maxRunning, Interlocked.Increment(ref running));
            await Task.Delay(20, cancellationToken);
            Interlocked.Decrement(ref running);
            finished.Writer.TryWrite(job.QuoteId);
        });
        await worker.StartAsync(CancellationToken.None);

        for (var id = 1; id <= 3; id++)
        {
            await queue.EnqueueAsync(new QuoteCreatedJob(id), CancellationToken.None);
        }

        using var cancellation = new CancellationTokenSource(Timeout);
        var order = new List<int>();
        for (var i = 0; i < 3; i++)
        {
            order.Add(await finished.Reader.ReadAsync(cancellation.Token));
        }

        order.Should().Equal(1, 2, 3);
        maxRunning.Should().Be(1);
        await worker.StopAsync(CancellationToken.None);
    }

    //Uses the real worker and its real 10-second delay
    [Fact]
    public async Task StopAsync_JobRunning_CancelsItPromptlyAndAbandonsQueuedJobs()
    {
        var queue = new QuoteJobQueue(capacity: 10);
        using var worker = new QuoteJobWorker(queue, NullLogger<QuoteJobWorker>.Instance);
        await queue.EnqueueAsync(new QuoteCreatedJob(1), CancellationToken.None);
        await queue.EnqueueAsync(new QuoteCreatedJob(2), CancellationToken.None);
        await worker.StartAsync(CancellationToken.None);
        SpinWait.SpinUntil(() => queue.Count == 1, Timeout).Should().BeTrue("the worker takes job 1");

        var stopwatch = Stopwatch.StartNew();
        await worker.StopAsync(CancellationToken.None);

        stopwatch.Elapsed.Should().BeLessThan(Timeout);
        worker.ExecuteTask!.IsCompletedSuccessfully.Should().BeTrue("cancellation is a normal stop");
        queue.Count.Should().Be(1, "job 2 is abandoned, not drained");
    }
}
