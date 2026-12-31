using System.Text.Json;
using Azure.Messaging.ServiceBus;
using Microsoft.Extensions.Options;

namespace QuotesApi.Messaging;

//Everything EmailWorker and AnalyticsWorker share: receiving, deduplication and settlement.
//Each message is settled exactly once: complete, abandon (retry) or dead-letter (give up).
public abstract class QuoteEventWorker(
    ServiceBusClient client,
    IServiceScopeFactory scopeFactory,
    IOptions<ServiceBusOptions> options,
    string subscriptionName,
    ILogger logger) : BackgroundService
{
    public const string InvalidPayloadReason = "Invalid payload";

    private string WorkerName => GetType().Name;

    //The worker's business operation. Throw to have the message retried.
    protected abstract Task HandleAsync(QuoteCreatedEvent quoteEvent, CancellationToken cancellationToken);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await using var processor = client.CreateProcessor(
            options.Value.TopicName,
            subscriptionName,
            new ServiceBusProcessorOptions
            {
                //Peek-lock with manual settlement: a message leaves the subscription only when we say so
                ReceiveMode = ServiceBusReceiveMode.PeekLock,
                AutoCompleteMessages = false,
                MaxConcurrentCalls = options.Value.MaxConcurrentCalls
            });
        processor.ProcessMessageAsync += ProcessMessageAsync;
        processor.ProcessErrorAsync += ProcessErrorAsync;

        try
        {
            await processor.StartProcessingAsync(stoppingToken);
            logger.LogInformation(
                "[{Worker}] Started on {Subscription} as {ConsumerId} with {MaxConcurrentCalls} concurrent calls",
                WorkerName,
                subscriptionName,
                processor.Identifier,
                options.Value.MaxConcurrentCalls);

            await Task.Delay(Timeout.Infinite, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            //Normal shutdown
        }

        //Stops receiving, cancels the handlers' token and waits for them to settle their messages
        await processor.StopProcessingAsync(CancellationToken.None);
        logger.LogInformation("[{Worker}] Stopped", WorkerName);
    }

    //Public so that tests can call it without a broker
    public async Task ProcessMessageAsync(ProcessMessageEventArgs args)
    {
        var message = args.Message;

        //Settlement below uses CancellationToken.None: during shutdown the args token is already
        //cancelled, and the broker must still be told what happened to the message
        if (!TryReadEvent(message.Body, out var quoteEvent))
        {
            //Retrying cannot repair the content
            await args.DeadLetterMessageAsync(
                message,
                InvalidPayloadReason,
                $"The body is not a valid {nameof(QuoteCreatedEvent)}: malformed JSON or a missing field.",
                CancellationToken.None);
            logger.LogError(
                "[{Worker}] Message {MessageId} dead-lettered. Reason: {Reason}.",
                WorkerName,
                message.MessageId,
                InvalidPayloadReason);
            return;
        }

        bool processed;
        try
        {
            //The worker is a singleton, so scoped services (DbContext) need a scope per message
            await using var scope = scopeFactory.CreateAsyncScope();
            var deduplication = scope.ServiceProvider.GetRequiredService<IMessageDeduplicationService>();

            processed = await deduplication.ProcessOnceAsync(
                subscriptionName,
                quoteEvent.MessageId,
                token => HandleAsync(quoteEvent, token),
                args.CancellationToken);
        }
        catch (OperationCanceledException) when (args.CancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(
                "[{Worker}] Message {MessageId} interrupted by shutdown. Abandoning for retry.",
                WorkerName,
                quoteEvent.MessageId);
            await args.AbandonMessageAsync(message, cancellationToken: CancellationToken.None);
            return;
        }
        catch (Exception exception)
        {
            //Assumed transient. If it is not, the broker dead-letters the message
            //once the subscription's maximum delivery count is used up.
            logger.LogError(
                exception,
                "[{Worker}] Message {MessageId} failed. Abandoning for retry. Delivery {DeliveryCount} from {Subscription}.",
                WorkerName,
                quoteEvent.MessageId,
                message.DeliveryCount,
                subscriptionName);
            await args.AbandonMessageAsync(message, cancellationToken: CancellationToken.None);
            return;
        }

        //Outside the try: if completing fails, the work is already committed. The broker redelivers
        //the message and deduplication skips it.
        await args.CompleteMessageAsync(message, CancellationToken.None);

        if (processed)
        {
            logger.LogInformation(
                "[{Worker}] Message {MessageId} processed successfully.",
                WorkerName,
                quoteEvent.MessageId);
        }
        else
        {
            logger.LogInformation(
                "[{Worker}] Duplicate message {MessageId} detected. Skipping.",
                WorkerName,
                quoteEvent.MessageId);
        }
    }

    //Connection, authorization and settlement errors. The processor keeps running and retries by itself.
    private Task ProcessErrorAsync(ProcessErrorEventArgs args)
    {
        logger.LogError(
            args.Exception,
            "[{Worker}] Service Bus error during {ErrorSource} on {EntityPath}",
            WorkerName,
            args.ErrorSource,
            args.EntityPath);

        return Task.CompletedTask;
    }

    private static bool TryReadEvent(
        BinaryData body,
        [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out QuoteCreatedEvent? quoteEvent)
    {
        try
        {
            quoteEvent = body.ToObjectFromJson<QuoteCreatedEvent>(JsonSerializerOptions.Web);
        }
        catch (JsonException)
        {
            quoteEvent = null;
        }

        //The deserializer leaves missing fields at their default value
        return quoteEvent is not null
            && quoteEvent.MessageId != Guid.Empty
            && quoteEvent.QuoteId > 0
            && !string.IsNullOrWhiteSpace(quoteEvent.Author)
            && quoteEvent.CreatedAt != default;
    }
}
