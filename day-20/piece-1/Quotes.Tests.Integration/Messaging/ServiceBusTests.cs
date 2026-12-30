using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Azure.Messaging.ServiceBus;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using QuotesApi.Data;
using QuotesApi.Messaging;

namespace Quotes.Tests.Integration.Messaging;

//The real publisher, workers and SQL deduplication against the Service Bus emulator
[Collection(SqlServerCollection.Name)]
public class ServiceBusTests(SqlServerContainerFixture sqlServer, ServiceBusEmulatorFixture serviceBus)
    : IClassFixture<ServiceBusEmulatorFixture>
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private static QuoteCreatedEvent NewEvent() => new(Guid.NewGuid(), 1, "Ada", DateTimeOffset.UtcNow);

    private static IOptions<ServiceBusOptions> CreateOptions(string topic, int maxConcurrentCalls = 1) =>
        Options.Create(new ServiceBusOptions
        {
            TopicName = topic,
            EmailSubscription = ServiceBusEmulatorFixture.Email,
            AnalyticsSubscription = ServiceBusEmulatorFixture.Analytics,
            MaxConcurrentCalls = maxConcurrentCalls
        });

    //The real EmailWorker with the simulated email replaced by the test's own work
    private sealed class TestEmailWorker(
        ServiceBusClient client,
        MessagingTestDatabase database,
        IOptions<ServiceBusOptions> options,
        Func<QuoteCreatedEvent, CancellationToken, Task> work)
        : EmailWorker(client, database.ScopeFactory, options, NullLogger<EmailWorker>.Instance)
    {
        protected override Task HandleAsync(QuoteCreatedEvent quoteEvent, CancellationToken cancellationToken) =>
            work(quoteEvent, cancellationToken);
    }

    private static async Task PublishAsync(ServiceBusClient client, string topic, params QuoteCreatedEvent[] events)
    {
        await using var publisher = new QuoteEventPublisher(
            client, CreateOptions(topic), NullLogger<QuoteEventPublisher>.Instance);
        foreach (var quoteEvent in events)
        {
            await publisher.PublishAsync(quoteEvent, CancellationToken.None);
        }
    }

    private static async Task<ServiceBusReceivedMessage?> ReceiveDeadLetterAsync(
        ServiceBusClient client, string topic, string subscription, TimeSpan wait)
    {
        await using var receiver = client.CreateReceiver(
            topic, subscription, new ServiceBusReceiverOptions { SubQueue = SubQueue.DeadLetter });
        return await receiver.ReceiveMessageAsync(wait);
    }

    private static async Task WaitUntilAsync(Func<Task<bool>> condition)
    {
        var stopwatch = Stopwatch.StartNew();
        while (!await condition())
        {
            Assert.True(stopwatch.Elapsed < Timeout, "Timed out waiting for the condition.");
            await Task.Delay(100);
        }
    }

    //End to end: POST, SQL outbox, relay, topic, both real workers started by the real host
    [Fact]
    public async Task CreateQuote_BothSubscriptionsProcessTheSameEvent()
    {
        using var factory = new QuotesWebApplicationFactory(sqlServer.ConnectionString);
        using var app = factory.WithWebHostBuilder(builder =>
        {
            //Not empty, so AddMessaging registers the real services; the client is then replaced
            builder.UseSetting("ServiceBus:FullyQualifiedNamespace", "emulator.invalid");
            builder.UseSetting("ServiceBus:TopicName", serviceBus.NextTopic());
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<ServiceBusClient>();
                services.AddSingleton(_ => serviceBus.CreateClient());
            });
        });
        using var client = app.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", factory.CreateInternalToken("alice"));

        var response = await client.PostAsJsonAsync("/api/quotes", new { author = "Ada", text = "Hello." });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        async Task<List<QuotesApi.Models.ProcessedMessage>> Processed()
        {
            await using var scope = app.Services.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<AppDbContext>()
                .ProcessedMessages.AsNoTracking().OrderBy(m => m.SubscriptionName).ToListAsync();
        }

        await WaitUntilAsync(async () => (await Processed()).Count == 2);
        var processed = await Processed();
        Assert.Equal(
            [ServiceBusEmulatorFixture.Analytics, ServiceBusEmulatorFixture.Email],
            processed.Select(m => m.SubscriptionName));
        Assert.Equal(processed[0].MessageId, processed[1].MessageId);

        //The consumers can finish before the relay has saved ProcessedAt
        async Task<QuotesApi.Models.OutboxMessage> Outbox()
        {
            await using var scope = app.Services.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<AppDbContext>()
                .OutboxMessages.AsNoTracking().SingleAsync();
        }

        await WaitUntilAsync(async () => (await Outbox()).ProcessedAt is not null);
        Assert.Equal((await Outbox()).Id, processed[0].MessageId);
    }

    [Fact]
    public async Task DuplicateMessageId_IsProcessedOnce()
    {
        await using var database = await MessagingTestDatabase.CreateAsync(sqlServer.ConnectionString);
        await using var client = serviceBus.CreateClient();
        var topic = serviceBus.NextTopic();
        var handled = new ConcurrentQueue<Guid>();
        using var worker = new TestEmailWorker(client, database, CreateOptions(topic), (quoteEvent, _) =>
        {
            handled.Enqueue(quoteEvent.MessageId);
            return Task.CompletedTask;
        });
        var duplicated = NewEvent();
        var last = NewEvent();
        await PublishAsync(client, topic, duplicated, duplicated, last);

        await worker.StartAsync(CancellationToken.None);

        //One call at a time, so when "last" is handled both copies have been dealt with
        await WaitUntilAsync(() => Task.FromResult(handled.Contains(last.MessageId)));
        await worker.StopAsync(CancellationToken.None);
        Assert.Equal([duplicated.MessageId, last.MessageId], handled);
    }

    //Each instance may handle only ONE message at a time, so two messages can only be in progress
    //together if both instances got one
    [Fact]
    public async Task TwoWorkerInstances_CompeteForMessagesFromOneSubscription()
    {
        await using var database = await MessagingTestDatabase.CreateAsync(sqlServer.ConnectionString);
        await using var client1 = serviceBus.CreateClient();
        await using var client2 = serviceBus.CreateClient();
        var topic = serviceBus.NextTopic();
        var handled = new ConcurrentQueue<(int Instance, Guid MessageId)>();
        var bothBusy = new CountdownEvent(2);
        Func<QuoteCreatedEvent, CancellationToken, Task> Work(int instance)
        {
            var isFirst = true;
            return async (quoteEvent, cancellationToken) =>
            {
                handled.Enqueue((instance, quoteEvent.MessageId));
                if (isFirst)
                {
                    isFirst = false;
                    bothBusy.Signal();
                    while (!bothBusy.IsSet)
                    {
                        await Task.Delay(20, cancellationToken);
                    }
                }
            };
        }

        using var worker1 = new TestEmailWorker(client1, database, CreateOptions(topic), Work(1));
        using var worker2 = new TestEmailWorker(client2, database, CreateOptions(topic), Work(2));
        await worker1.StartAsync(CancellationToken.None);
        await worker2.StartAsync(CancellationToken.None);
        var events = Enumerable.Range(0, 10).Select(_ => NewEvent()).ToArray();
        await PublishAsync(client1, topic, events);

        await WaitUntilAsync(() => Task.FromResult(handled.Count >= events.Length));
        await worker1.StopAsync(CancellationToken.None);
        await worker2.StopAsync(CancellationToken.None);

        Assert.Equal([1, 2], handled.Select(h => h.Instance).Distinct().Order());
        //Shared out, not copied: every message went to exactly one instance
        Assert.Equal(events.Select(e => e.MessageId).Order(), handled.Select(h => h.MessageId).Order());
    }

    //The other kind of parallelism: one instance, one processor, several calls at once
    [Fact]
    public async Task OneWorkerInstance_MaxConcurrentCalls_HandlesSeveralMessagesAtOnce()
    {
        await using var database = await MessagingTestDatabase.CreateAsync(sqlServer.ConnectionString);
        await using var client = serviceBus.CreateClient();
        var topic = serviceBus.NextTopic();
        var running = 0;
        var maxRunning = 0;
        var done = 0;
        var gate = new object();
        using var worker = new TestEmailWorker(
            client, database, CreateOptions(topic, maxConcurrentCalls: 3), async (_, cancellationToken) =>
            {
                lock (gate)
                {
                    maxRunning = Math.Max(maxRunning, ++running);
                }

                await Task.Delay(500, cancellationToken);
                lock (gate)
                {
                    running--;
                    done++;
                }
            });
        await PublishAsync(client, topic, [.. Enumerable.Range(0, 9).Select(_ => NewEvent())]);

        await worker.StartAsync(CancellationToken.None);

        await WaitUntilAsync(() => Task.FromResult(done == 9));
        await worker.StopAsync(CancellationToken.None);
        Assert.Equal(3, maxRunning);
    }

    [Fact]
    public async Task TransientFailure_IsRetriedAndThenSucceeds()
    {
        await using var database = await MessagingTestDatabase.CreateAsync(sqlServer.ConnectionString);
        await using var client = serviceBus.CreateClient();
        var topic = serviceBus.NextTopic();
        var attempts = 0;
        using var worker = new TestEmailWorker(client, database, CreateOptions(topic), (_, _) =>
            ++attempts < 3 ? throw new TimeoutException("Not yet.") : Task.CompletedTask);
        var quoteEvent = NewEvent();
        await PublishAsync(client, topic, quoteEvent);

        await worker.StartAsync(CancellationToken.None);

        await WaitUntilAsync(async () => await database.CountProcessedAsync(quoteEvent.MessageId) == 1);
        await worker.StopAsync(CancellationToken.None);
        Assert.Equal(3, attempts);
        Assert.Null(await ReceiveDeadLetterAsync(
            client, topic, ServiceBusEmulatorFixture.Email, TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public async Task EveryDeliveryFails_BrokerDeadLettersAfterFiveAttempts()
    {
        await using var database = await MessagingTestDatabase.CreateAsync(sqlServer.ConnectionString);
        await using var client = serviceBus.CreateClient();
        var topic = serviceBus.NextTopic();
        var attempts = 0;
        using var worker = new TestEmailWorker(client, database, CreateOptions(topic), (_, _) =>
        {
            attempts++;
            throw new TimeoutException("Always fails.");
        });
        var quoteEvent = NewEvent();
        await PublishAsync(client, topic, quoteEvent);

        await worker.StartAsync(CancellationToken.None);

        var deadLetter = await ReceiveDeadLetterAsync(client, topic, ServiceBusEmulatorFixture.Email, Timeout);
        await worker.StopAsync(CancellationToken.None);
        Assert.NotNull(deadLetter);
        Assert.Equal(quoteEvent.MessageId.ToString(), deadLetter.MessageId);
        Assert.Equal("MaxDeliveryCountExceeded", deadLetter.DeadLetterReason);
        Assert.Equal(5, attempts);
        Assert.Equal(0, await database.CountProcessedAsync(quoteEvent.MessageId));

        //Each subscription has its own copy and its own dead-letter queue
        Assert.Null(await ReceiveDeadLetterAsync(
            client, topic, ServiceBusEmulatorFixture.Analytics, TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public async Task InvalidPayload_IsDeadLetteredOnTheFirstDelivery()
    {
        await using var database = await MessagingTestDatabase.CreateAsync(sqlServer.ConnectionString);
        await using var client = serviceBus.CreateClient();
        var topic = serviceBus.NextTopic();
        var handled = 0;
        using var worker = new TestEmailWorker(client, database, CreateOptions(topic), (_, _) =>
        {
            handled++;
            return Task.CompletedTask;
        });
        await using (var sender = client.CreateSender(topic))
        {
            await sender.SendMessageAsync(new ServiceBusMessage("not json") { MessageId = "bad-1" });
        }

        await worker.StartAsync(CancellationToken.None);

        var deadLetter = await ReceiveDeadLetterAsync(client, topic, ServiceBusEmulatorFixture.Email, Timeout);
        await worker.StopAsync(CancellationToken.None);
        Assert.NotNull(deadLetter);
        Assert.Equal("bad-1", deadLetter.MessageId);
        Assert.Equal(QuoteEventWorker.InvalidPayloadReason, deadLetter.DeadLetterReason);
        Assert.Contains(nameof(QuoteCreatedEvent), deadLetter.DeadLetterErrorDescription);
        Assert.Equal(0, handled);
    }

    [Fact]
    public async Task ShutdownDuringWork_StopsPromptlyAndAnotherInstanceTakesTheMessage()
    {
        await using var database = await MessagingTestDatabase.CreateAsync(sqlServer.ConnectionString);
        await using var client = serviceBus.CreateClient();
        var topic = serviceBus.NextTopic();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var stopped = new TestEmailWorker(client, database, CreateOptions(topic), async (_, cancellationToken) =>
        {
            started.TrySetResult();
            await Task.Delay(System.Threading.Timeout.Infinite, cancellationToken);
        });
        var quoteEvent = NewEvent();
        await PublishAsync(client, topic, quoteEvent);
        await stopped.StartAsync(CancellationToken.None);
        await started.Task.WaitAsync(Timeout);

        var stopwatch = Stopwatch.StartNew();
        await stopped.StopAsync(CancellationToken.None);

        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(10), $"Stopping took {stopwatch.Elapsed}");
        Assert.True(stopped.ExecuteTask!.IsCompletedSuccessfully);
        Assert.Equal(0, await database.CountProcessedAsync(quoteEvent.MessageId));

        using var next = new TestEmailWorker(client, database, CreateOptions(topic), (_, _) => Task.CompletedTask);
        await next.StartAsync(CancellationToken.None);
        //Well within the 1-minute lock: the message was released, it did not have to time out
        await WaitUntilAsync(async () => await database.CountProcessedAsync(quoteEvent.MessageId) == 1);
        await next.StopAsync(CancellationToken.None);
    }
}
