using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using QuotesApi.Data;
using QuotesApi.Messaging;
using QuotesApi.Models;

namespace Quotes.Tests.Integration.Messaging;

//Against a real SQL Server, because its unique index and locking are what is being tested
[Collection(SqlServerCollection.Name)]
public class MessageDeduplicationServiceTests(SqlServerContainerFixture sqlServer)
{
    private const string Email = "email-subscription";
    private const string Analytics = "analytics-subscription";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    //Its own scope, DbContext and connection, like a separate consumer
    private static async Task<bool> ProcessAsync(
        MessagingTestDatabase database,
        string subscription,
        Guid messageId,
        Func<AppDbContext, Task> operation)
    {
        await using var scope = database.ScopeFactory.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await scope.ServiceProvider.GetRequiredService<IMessageDeduplicationService>()
            .ProcessOnceAsync(subscription, messageId, _ => operation(context), CancellationToken.None);
    }

    [Fact]
    public async Task SameMessage_RunsOncePerSubscription()
    {
        await using var database = await MessagingTestDatabase.CreateAsync(sqlServer.ConnectionString);
        var messageId = Guid.NewGuid();
        var runs = new List<string>();
        Task<bool> Process(string subscription) => ProcessAsync(database, subscription, messageId, _ =>
        {
            runs.Add(subscription);
            return Task.CompletedTask;
        });

        Assert.True(await Process(Email));
        Assert.False(await Process(Email));
        Assert.True(await Process(Analytics));
        Assert.False(await Process(Analytics));

        Assert.Equal([Email, Analytics], runs);
        Assert.Equal(2, await database.CountProcessedAsync(messageId));
    }

    [Fact]
    public async Task ConcurrentDuplicates_OnlyOneConsumerRunsTheOperation()
    {
        await using var database = await MessagingTestDatabase.CreateAsync(sqlServer.ConnectionString);
        var messageId = Guid.NewGuid();
        var runs = 0;

        var results = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ =>
            ProcessAsync(database, Email, messageId, async _ =>
            {
                Interlocked.Increment(ref runs);
                //Long enough for the others to arrive while this transaction is still open
                await Task.Delay(500);
            }))).WaitAsync(Timeout);

        Assert.Equal(1, runs);
        Assert.Single(results, processed => processed);
        Assert.Equal(1, await database.CountProcessedAsync(messageId));
    }

    [Fact]
    public async Task ConcurrentDuplicate_FirstConsumerFails_SecondTakesOver()
    {
        await using var database = await MessagingTestDatabase.CreateAsync(sqlServer.ConnectionString);
        var messageId = Guid.NewGuid();
        var firstIsRunning = new TaskCompletionSource();
        var failFirst = new TaskCompletionSource();

        var first = ProcessAsync(database, Email, messageId, async _ =>
        {
            firstIsRunning.SetResult();
            await failFirst.Task;
            throw new InvalidOperationException("The first consumer fails.");
        });
        await firstIsRunning.Task.WaitAsync(Timeout);
        var second = ProcessAsync(database, Email, messageId, _ => Task.CompletedTask);

        await Task.Delay(500);
        Assert.False(second.IsCompleted, "the second consumer must wait for the first one's outcome");
        failFirst.SetResult();

        await Assert.ThrowsAsync<InvalidOperationException>(() => first);
        Assert.True(await second.WaitAsync(Timeout));
        Assert.Equal(1, await database.CountProcessedAsync(messageId));
    }

    //EF's retry strategy treats TimeoutException as transient and would rerun the operation by itself
    [Fact]
    public async Task OperationTimesOut_IsNotRerunWithinTheSameDelivery()
    {
        await using var database = await MessagingTestDatabase.CreateAsync(sqlServer.ConnectionString);
        var messageId = Guid.NewGuid();
        var runs = 0;

        await Assert.ThrowsAsync<TimeoutException>(() => ProcessAsync(database, Email, messageId, _ =>
        {
            runs++;
            throw new TimeoutException("For example an email server that does not answer.");
        }));

        Assert.Equal(1, runs);
        Assert.Equal(0, await database.CountProcessedAsync(messageId));
    }

    [Fact]
    public async Task OperationWritesThenFails_RollsBackBothItsWritesAndTheProcessedMessage()
    {
        await using var database = await MessagingTestDatabase.CreateAsync(sqlServer.ConnectionString);
        var messageId = Guid.NewGuid();
        async Task Write(AppDbContext context)
        {
            context.Quotes.Add(Quote.Create("Ada", "Written by the operation.", "owner-1"));
            await context.SaveChangesAsync();
        }

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ProcessAsync(database, Email, messageId, async context =>
            {
                await Write(context);
                throw new InvalidOperationException("Fails after writing.");
            }));

        Assert.Equal(0, await database.UseContextAsync(context => context.Quotes.CountAsync()));
        Assert.Equal(0, await database.CountProcessedAsync(messageId));

        //The retry is not mistaken for a duplicate, and commits both
        Assert.True(await ProcessAsync(database, Email, messageId, Write));
        Assert.Equal(1, await database.UseContextAsync(context => context.Quotes.CountAsync()));
        Assert.Equal(1, await database.CountProcessedAsync(messageId));
    }
}
