using MediatR;
using QuotesApi.Models;

namespace QuotesApi.QuotesCommandQueries.Commands;

//Write request: "create this quote for this owner". Returns the created quote so POST keeps its 201 body.
public sealed record CreateQuoteCommand(string Author, string Text, string OwnerId)
    : IRequest<QuoteResponse>;
