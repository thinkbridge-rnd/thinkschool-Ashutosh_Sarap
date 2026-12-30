using Microsoft.EntityFrameworkCore;
using QuotesApi.Data;
using QuotesApi.Models;

namespace QuotesApi.Repositories;

public sealed class QuoteRepository(
    AppDbContext dbContext,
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

    public async Task<Quote> CreateAsync(
        Quote quote,
        CancellationToken cancellationToken)
    {
        await dbContext.Quotes.AddAsync(quote, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);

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
