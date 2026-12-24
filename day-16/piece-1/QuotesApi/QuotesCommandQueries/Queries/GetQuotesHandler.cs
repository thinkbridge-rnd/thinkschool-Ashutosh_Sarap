using MediatR;
using Microsoft.EntityFrameworkCore;
using QuotesApi.Data;
using QuotesApi.Models;

namespace QuotesApi.QuotesCommandQueries.Queries;

//Read side: queries the DbContext directly and projects into the read model,
//so SQL selects only Id, Author and Content and no Quote entity is built or tracked
public sealed class GetQuotesHandler(AppDbContext dbContext)
    : IRequestHandler<GetQuotesQuery, PagedQuotesResponse>
{
    public async Task<PagedQuotesResponse> Handle(
        GetQuotesQuery query,
        CancellationToken cancellationToken)
    {
        //The soft-delete query filter (!IsDeleted) still applies to both queries below
        var quotes = dbContext.Quotes.AsNoTracking();

        var totalCount = await quotes.CountAsync(cancellationToken);

        var items = await quotes
            .OrderBy(quote => quote.Id)
            .Skip(checked((query.Page - 1) * query.Size))
            .Take(query.Size)
            .Select(quote => new QuoteReadModel(quote.Id, quote.Author, quote.Content))
            .ToListAsync(cancellationToken);

        return new PagedQuotesResponse(items, query.Page, query.Size, totalCount);
    }
}
