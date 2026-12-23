using MediatR;
using QuotesApi.Models;
using QuotesApi.Repositories;

namespace QuotesApi.QuotesCommandQueries.Commands;

//Write side: goes through the domain model and the repository, never straight to SQL
public sealed class CreateQuoteHandler(IQuoteRepository quoteRepository)
    : IRequestHandler<CreateQuoteCommand, QuoteResponse>
{
    public async Task<QuoteResponse> Handle(
        CreateQuoteCommand command,
        CancellationToken cancellationToken)
    {
        //Domain rules live in Quote.Create; violations throw DomainException (mapped to 400)
        var quote = Quote.Create(command.Author, command.Text, command.OwnerId);

        var createdQuote = await quoteRepository.CreateAsync(quote, cancellationToken);

        return new QuoteResponse(createdQuote.Id, createdQuote.Author, createdQuote.Content);
    }
}
