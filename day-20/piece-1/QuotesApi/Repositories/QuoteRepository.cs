using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using QuotesApi.Data;
using QuotesApi.Interfaces;
using QuotesApi.Messaging;
using QuotesApi.Models;

namespace QuotesApi.Repositories;

public sealed class QuoteRepository(
    AppDbContext dbContext,
    IIdGenerator idGenerator,
    IClock clock,
    ILogger<QuoteRepository> logger) : IQuoteRepository
{
    public async Task<(IReadOnlyList<Quote> Quotes, int TotalCount)> GetQuotesAsync(
        int page,
        int size,
        CancellationToken cancellationToken)
    {
        var totalCount = await dbContext.Quotes.CountAsync(cancellationToken);
        var quotes = await dbContext.Quotes
            .AsNoTracking()
            .OrderBy(quote => quote.Id)
            .Skip(checked((page - 1) * size))
            .Take(size)
            .ToListAsync(cancellationToken);

        logger.LogDebug(
            "Retrieved {QuoteCount} quotes for page {Page} with size {Size}",
            quotes.Count,
            page,
            size);

        return (quotes, totalCount);
    }

    public async Task<Quote?> GetByIdAsync(
        int id,
        CancellationToken cancellationToken)
    {
        var quote = await dbContext.Quotes
            .AsNoTracking()
            .FirstOrDefaultAsync(item => item.Id == id, cancellationToken);

        logger.LogDebug(
            "Quote lookup for {QuoteId} returned {Found}",
            id,
            quote is not null);

        return quote;
    }

    //Saves the quote and its QuoteCreatedEvent in one transaction; OutboxRelay publishes the event later
    public async Task<Quote> CreateAsync(
        Quote quote,
        CancellationToken cancellationToken)
    {
        //Chosen once, so a rerun of the block below saves the same event
        var messageId = idGenerator.NewId();
        var createdAt = clock.UtcNow;

        //EnableRetryOnFailure only allows a manual transaction inside its execution strategy,
        //which reruns the whole block after a transient SQL error
        var strategy = dbContext.Database.CreateExecutionStrategy();
        await strategy.ExecuteInTransactionAsync(
            async token =>
            {
                //A rerun must not see entities tracked by the failed attempt, nor the id it was given
                dbContext.ChangeTracker.Clear();
                dbContext.Entry(quote).Property(q => q.Id).CurrentValue = 0;

                //Saved first because the event needs the id that SQL Server generates
                dbContext.Quotes.Add(quote);
                await dbContext.SaveChangesAsync(token);

                var quoteEvent = new QuoteCreatedEvent(messageId, quote.Id, quote.Author, createdAt);
                dbContext.OutboxMessages.Add(new OutboxMessage(
                    messageId,
                    nameof(QuoteCreatedEvent),
                    JsonSerializer.Serialize(quoteEvent, JsonSerializerOptions.Web),
                    createdAt));
                await dbContext.SaveChangesAsync(token);
            },
            //Asked when the connection breaks during the commit: without it, a commit that did
            //succeed would be rerun and create the quote twice
            token => dbContext.OutboxMessages.AnyAsync(m => m.Id == messageId, token),
            cancellationToken);

        logger.LogInformation("Created quote {QuoteId}", quote.Id);
        return quote;
    }

    public async Task<bool> DeleteAsync(
        int id,
        CancellationToken cancellationToken)
    {
        var quote = await dbContext.Quotes
            .FirstOrDefaultAsync(item => item.Id == id, cancellationToken);

        if (quote is null)
        {
            logger.LogDebug("Quote {QuoteId} was not found for deletion", id);
            return false;
        }

        quote.Delete();
        await dbContext.SaveChangesAsync(cancellationToken);

        logger.LogInformation("Deleted quote {QuoteId}", id);
        return true;
    }
}
