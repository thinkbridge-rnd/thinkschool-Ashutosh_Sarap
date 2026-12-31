using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using QuotesApi.Data;
using QuotesApi.Interfaces;
using QuotesApi.Models;

namespace QuotesApi.Messaging;

//Publishes the events that QuoteRepository saved in OutboxMessages. Delivery is at least once: a crash
//between publishing and saving ProcessedAt publishes the event again with the same MessageId, and the
//consumers skip it (see MessageDeduplicationService).
//LIMITATION: rows are not locked, so several app instances can publish the same event. That is only
//extra traffic, for the same reason.
public class OutboxRelay(
    IServiceScopeFactory scopeFactory,
    IQuoteEventPublisher publisher,
    IClock clock,
    ILogger<OutboxRelay> logger) : BackgroundService
{
    private const int BatchSize = 20;

    private static readonly TimeSpan PollingInterval = TimeSpan.FromSeconds(5);

    //The longest one message waits for Service Bus; the SDK's own retries could take minutes
    private static readonly TimeSpan PublishTimeout = TimeSpan.FromSeconds(10);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation("Outbox relay started, polling every {PollingInterval}", PollingInterval);

        try
        {
            while (true)
            {
                try
                {
                    await PublishPendingAsync(stoppingToken);
                }
                catch (Exception exception) when (!IsShutdown(exception, stoppingToken))
                {
                    //Usually the database is unavailable. An exception that escapes would stop the whole app.
                    logger.LogError(exception, "Outbox relay could not read pending messages. Retrying.");
                }

                await Task.Delay(PollingInterval, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            //Normal shutdown. Unpublished messages are still pending in the table.
        }

        logger.LogInformation("Outbox relay stopped");
    }

    //Tries each message in the oldest batch once. Public so that tests can call it without the polling loop.
    public async Task PublishPendingAsync(CancellationToken cancellationToken)
    {
        //The relay is a singleton, so the scoped DbContext needs a scope per batch
        await using var scope = scopeFactory.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var pending = await dbContext.OutboxMessages
            .Where(m => m.ProcessedAt == null)
            .OrderBy(m => m.CreatedAt)
            .Take(BatchSize)
            .ToListAsync(cancellationToken);

        //No transaction is open here: each message is published first and then saved on its own
        foreach (var message in pending)
        {
            try
            {
                await PublishAsync(message, cancellationToken);

                //Not cancellable: the event is already published, and stopping now would publish it again
                message.MarkProcessed(clock.UtcNow);
                await dbContext.SaveChangesAsync(CancellationToken.None);
            }
            catch (Exception exception) when (!IsShutdown(exception, cancellationToken))
            {
                //Continue with the next message, so that one bad message cannot block the others
                logger.LogError(
                    exception,
                    "Outbox message {MessageId} was not published and marked as processed. It will be retried.",
                    message.Id);
                continue;
            }

            logger.LogInformation("Outbox message {MessageId} published and marked as processed", message.Id);
        }
    }

    //A publish timeout is also an OperationCanceledException, but then the app is not stopping
    private static bool IsShutdown(Exception exception, CancellationToken stoppingToken) =>
        exception is OperationCanceledException && stoppingToken.IsCancellationRequested;

    private async Task PublishAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        if (message.EventType != nameof(QuoteCreatedEvent))
        {
            throw new InvalidOperationException($"Unknown outbox event type '{message.EventType}'.");
        }

        var quoteEvent = JsonSerializer.Deserialize<QuoteCreatedEvent>(message.Payload, JsonSerializerOptions.Web)
            ?? throw new JsonException("The outbox payload is null.");

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(PublishTimeout);
        await publisher.PublishAsync(quoteEvent, timeout.Token);
    }
}
