using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using QuotesApi.QuotesCommandQueries.Queries;

namespace QuotesApi.Models;

//Request body for creating a quote
public sealed record CreateQuoteRequest
{
    //The quote author's name
    [Required(ErrorMessage = "Author is required."), StringLength(Quote.AuthorMaxLength)]
    public string Author { get; init; } = string.Empty;

    //The text of the quote
    [Required(ErrorMessage = "Text is required."), StringLength(Quote.TextMaxLength)]
    public string Text { get; init; } = string.Empty;
}

//A quote returned by the API
public sealed record QuoteResponse(int Id, string Author, string? Text);

//A page of quotes and its pagination metadata.
//ImmutableObject lets HybridCache hand the same instance to every request instead of deserializing a
//copy per cache hit, so never modify a response after creating it.
[ImmutableObject(true)]
public sealed record PagedQuotesResponse(
    IReadOnlyList<QuoteReadModel> Items,
    int Page,
    int Size,
    int TotalCount);
