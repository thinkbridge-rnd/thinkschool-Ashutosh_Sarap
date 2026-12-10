namespace QuotesApi.Models;

public sealed record CollectionItem
{
    private CollectionItem()
    {
    }

    internal CollectionItem(int quoteId, DateTime addedAt)
    {
        QuoteId = quoteId;
        AddedAt = addedAt;
    }

    public int QuoteId { get; private init; }

    public DateTime AddedAt { get; private init; }
}
