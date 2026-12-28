using MediatR;
using QuotesApi.Models;

namespace QuotesApi.QuotesCommandQueries.Queries;

//Same read as GetQuotesQuery, answered with Dapper instead of EF Core (for the EF Core vs Dapper comparison).
//A separate type because MediatR allows only one handler per request type.
public sealed record GetQuotesDapperQuery(int Page, int Size) : IRequest<PagedQuotesResponse>;
