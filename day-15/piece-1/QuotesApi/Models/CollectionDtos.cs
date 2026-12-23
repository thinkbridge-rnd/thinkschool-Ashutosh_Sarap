using System.ComponentModel.DataAnnotations;

namespace QuotesApi.Models;

//Request body for creating a collection. Name rules are enforced by the Collection aggregate.
//There is no OwnerId: the owner is always the signed-in caller, taken from the access token.
public sealed record CreateCollectionRequest
{
    public string Name { get; init; } = string.Empty;
}

//Request body for adding a quote to a collection
public sealed record AddCollectionItemRequest
{
    [Range(1, int.MaxValue, ErrorMessage = "QuoteId must be a positive number.")]
    public int QuoteId { get; init; }
}

//A quote reference inside a collection
public sealed record CollectionItemResponse(int QuoteId, DateTime AddedAt);

//A collection returned by the API
public sealed record CollectionResponse(
    int Id,
    string Name,
    string OwnerId,
    IReadOnlyList<CollectionItemResponse> Items);
