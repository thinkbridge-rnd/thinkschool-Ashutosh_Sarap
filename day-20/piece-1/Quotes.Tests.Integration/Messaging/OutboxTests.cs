using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Quotes.Tests.Integration.Fakes;
using QuotesApi.InterfaceImplementation;
using QuotesApi.Messaging;
using QuotesApi.Models;
using QuotesApi.Repositories;

namespace Quotes.Tests.Integration.Messaging;

//The atomic write in QuoteRepository and the relay, on a real SQL Server with the app's retry setting.
//The publisher is a fake here; ServiceBusTests covers the whole path through a broker.
[Collection(SqlServerCollection.Name)]
public class OutboxTests(SqlServerContainerFixture sqlServer)
{
    private static readonly FakeClock Clock = new(new DateTimeOffset(2026, 1, 15, 9, 30, 0, TimeSpan.Zero));

    //Fails the first command that contains the given SQL
    private sealed class FailOnce(string sql, Exception failure) : DbCommandInterceptor
    {
        public bool Failed { get; private set; }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            if (!Failed && command.CommandText.Contains(sql))
            {
                Failed = true;
                throw failure;
            }

            return ValueTask.FromResult(result);
        }
    }

    //The commit reaches SQL Server, but the connection "breaks" before the app hears about it
    private sealed class LoseFirstCommitReply : DbTransactionInterceptor
    {
        public bool Failed { get; private set; }

        public override Task TransactionCommittedAsync(
            DbTransaction transaction,
            TransactionEndEventData eventData,
            CancellationToken cancellationToken = default)
        {
            if (Failed)
            {
                return Task.CompletedTask;
            }

            Failed = true;
            throw new TimeoutException("Simulated lost commit reply.");
        }
    }

    private sealed class FakePublisher : IQuoteEventPublisher
    {
        public List<QuoteCreatedEvent> Attempts { get; } = [];

        public Func<QuoteCreatedEvent, bool> ShouldFail { get; set; } = _ => false;

        public Task PublishAsync(QuoteCreatedEvent quoteEvent, CancellationToken cancellationToken)
        {
            Attempts.Add(quoteEvent);
            return ShouldFail(quoteEvent)
                ? Task.FromException(new InvalidOperationException("Service Bus is down."))
                : Task.CompletedTask;
        }
    }

    private Task<MessagingTestDatabase> CreateDatabaseAsync(params IInterceptor[] interceptors) =>
        MessagingTestDatabase.CreateAsync(sqlServer.ConnectionString, interceptors);

    private static Task<Quote> CreateQuoteAsync(MessagingTestDatabase database, string author = "Ada") =>
        database.UseContextAsync(context =>
            new QuoteRepository(context, new GuidIdGenerator(), Clock, NullLogger<QuoteRepository>.Instance)
                .CreateAsync(Quote.Create(author, "Hello.", "alice"), CancellationToken.None));

    private static async Task RelayOnceAsync(MessagingTestDatabase database, IQuoteEventPublisher publisher)
    {
        using var relay = new OutboxRelay(
            database.ScopeFactory, publisher, Clock, NullLogger<OutboxRelay>.Instance);
        await relay.PublishPendingAsync(CancellationToken.None);
    }

    private static Task<List<OutboxMessage>> OutboxAsync(MessagingTestDatabase database) =>
        database.UseContextAsync(context => context.OutboxMessages.AsNoTracking().ToListAsync());

    private static Task<List<Quote>> QuotesAsync(MessagingTestDatabase database) =>
        database.UseContextAsync(context => context.Quotes.AsNoTracking().ToListAsync());

    //The relay reads back exactly the event of the quote that was saved
    private static async Task AssertOneQuoteWithItsEventAsync(MessagingTestDatabase database, Quote returned)
    {
        var saved = Assert.Single(await QuotesAsync(database));
        Assert.Equal(returned.Id, saved.Id);
        var message = Assert.Single(await OutboxAsync(database));

        var publisher = new FakePublisher();
        await RelayOnceAsync(database, publisher);
        Assert.Equal(
            new QuoteCreatedEvent(message.Id, saved.Id, "Ada", Clock.UtcNow),
            Assert.Single(publisher.Attempts));
    }

    [Fact]
    public async Task OutboxInsertFails_QuoteIsRolledBack()
    {
        var failure = new FailOnce("INSERT INTO [OutboxMessages]", new InvalidOperationException("Not transient."));
        await using var database = await CreateDatabaseAsync(failure);

        await Assert.ThrowsAnyAsync<Exception>(() => CreateQuoteAsync(database));

        Assert.True(failure.Failed);
        Assert.Empty(await QuotesAsync(database));
        Assert.Empty(await OutboxAsync(database));
    }

    [Fact]
    public async Task TransientFailureInTheTransaction_RetrySavesOneQuoteWithItsEvent()
    {
        var failure = new FailOnce("INSERT INTO [OutboxMessages]", new TimeoutException("Transient."));
        await using var database = await CreateDatabaseAsync(failure);

        var quote = await CreateQuoteAsync(database);

        Assert.True(failure.Failed);
        await AssertOneQuoteWithItsEventAsync(database, quote);
    }

    [Fact]
    public async Task CommitReplyIsLost_QuoteIsNotCreatedTwice()
    {
        var failure = new LoseFirstCommitReply();
        //Migrations commit too, so migrate first and only then attach the interceptor
        await using var database = await CreateDatabaseAsync();
        await using var faulty = database.WithInterceptors(failure);

        var quote = await CreateQuoteAsync(faulty);

        Assert.True(failure.Failed);
        await AssertOneQuoteWithItsEventAsync(database, quote);
    }

    [Fact]
    public async Task PublishingSucceeds_MarksTheMessageProcessedAndDoesNotSendItAgain()
    {
        await using var database = await CreateDatabaseAsync();
        await CreateQuoteAsync(database);
        Assert.Null(Assert.Single(await OutboxAsync(database)).ProcessedAt);
        var publisher = new FakePublisher();

        await RelayOnceAsync(database, publisher);
        await RelayOnceAsync(database, publisher);

        Assert.Single(publisher.Attempts);
        Assert.Equal(Clock.UtcNow, Assert.Single(await OutboxAsync(database)).ProcessedAt);
    }

    [Fact]
    public async Task PublishingFails_LeavesTheMessagePendingAndRetriesTheSameEvent()
    {
        await using var database = await CreateDatabaseAsync();
        await CreateQuoteAsync(database);
        var publisher = new FakePublisher { ShouldFail = _ => true };

        await RelayOnceAsync(database, publisher);
        Assert.Null(Assert.Single(await OutboxAsync(database)).ProcessedAt);

        publisher.ShouldFail = _ => false;
        await RelayOnceAsync(database, publisher);

        Assert.NotNull(Assert.Single(await OutboxAsync(database)).ProcessedAt);
        Assert.Equal(2, publisher.Attempts.Count);
        Assert.Equal(publisher.Attempts[0], publisher.Attempts[1]);
    }

    //The expected duplicate: published, but the app could not record it
    [Fact]
    public async Task MarkingProcessedFailsAfterPublishing_SendsAgainWithTheSameMessageId()
    {
        var failure = new FailOnce("UPDATE [OutboxMessages]", new InvalidOperationException("Crash."));
        await using var database = await CreateDatabaseAsync(failure);
        await CreateQuoteAsync(database);
        var publisher = new FakePublisher();

        await RelayOnceAsync(database, publisher);
        Assert.True(failure.Failed);
        Assert.Null(Assert.Single(await OutboxAsync(database)).ProcessedAt);
        await RelayOnceAsync(database, publisher);

        Assert.Equal(2, publisher.Attempts.Count);
        Assert.Equal(publisher.Attempts[0].MessageId, publisher.Attempts[1].MessageId);
        Assert.NotNull(Assert.Single(await OutboxAsync(database)).ProcessedAt);
    }

    [Fact]
    public async Task OneMessageFails_TheOthersAreStillPublished()
    {
        await using var database = await CreateDatabaseAsync();
        await database.UseContextAsync(context =>
        {
            context.OutboxMessages.Add(new OutboxMessage(
                Guid.NewGuid(), nameof(QuoteCreatedEvent), "not json", Clock.UtcNow.AddMinutes(-1)));
            return context.SaveChangesAsync();
        });
        await CreateQuoteAsync(database, "Bad");
        await CreateQuoteAsync(database, "Good");

        await RelayOnceAsync(database, new FakePublisher { ShouldFail = e => e.Author == "Bad" });

        var messages = await OutboxAsync(database);
        Assert.Equal(3, messages.Count);
        Assert.Contains("Good", Assert.Single(messages, m => m.ProcessedAt is not null).Payload);
    }

    [Fact]
    public async Task UnconfiguredPublisher_NeverMarksAMessageProcessed()
    {
        await using var database = await CreateDatabaseAsync();
        await CreateQuoteAsync(database);

        await RelayOnceAsync(database, new UnconfiguredQuoteEventPublisher());

        Assert.Null(Assert.Single(await OutboxAsync(database)).ProcessedAt);
    }
}
