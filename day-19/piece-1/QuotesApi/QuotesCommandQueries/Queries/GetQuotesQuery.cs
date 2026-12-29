using MediatR;
using QuotesApi.Models;

namespace QuotesApi.QuotesCommandQueries.Queries;

//Read request: one page of quotes. Page and Size are already validated by the endpoint.
public sealed record GetQuotesQuery(int Page, int Size) : IRequest<PagedQuotesResponse>;
