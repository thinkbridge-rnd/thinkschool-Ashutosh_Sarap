namespace QuotesApi.BackgroundJobs;

//Processes queued jobs one at a time, off the request path.
//Shutdown policy: stop promptly. The running job is cancelled and queued jobs are abandoned.
//That is acceptable only because the work is simulated and the quote itself is already saved.
public class QuoteJobWorker(IQuoteJobQueue queue, ILogger<QuoteJobWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var job in queue.ReadAllAsync(stoppingToken))
            {
                await ProcessAsync(job, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            //Normal shutdown, whether the worker was idle or in the middle of a job
            logger.LogInformation(
                "Quote job worker stopped; {AbandonedCount} queued jobs abandoned",
                queue.Count);
        }
    }

    private async Task ProcessAsync(QuoteCreatedJob job, CancellationToken stoppingToken)
    {
        logger.LogInformation("Started simulated processing for quote {QuoteId}", job.QuoteId);

        try
        {
            await DoWorkAsync(job, stoppingToken);

            logger.LogInformation("Completed simulated processing for quote {QuoteId}", job.QuoteId);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            logger.LogWarning(
                "Cancelled simulated processing for quote {QuoteId}: the application is stopping",
                job.QuoteId);

            //Rethrow so ExecuteAsync stops instead of taking the next queued job
            throw;
        }
        catch (Exception exception)
        {
            //One bad job must not end the loop: an exception leaving ExecuteAsync stops the whole host
            logger.LogError(
                exception,
                "Failed simulated processing for quote {QuoteId}; the job is not retried",
                job.QuoteId);
        }
    }

    //SIMULATED: stands in for slow, non-critical work. Virtual so tests can replace the delay.
    protected virtual async Task DoWorkAsync(QuoteCreatedJob job, CancellationToken cancellationToken) =>
        await Task.Delay(TimeSpan.FromSeconds(10), cancellationToken);
}
