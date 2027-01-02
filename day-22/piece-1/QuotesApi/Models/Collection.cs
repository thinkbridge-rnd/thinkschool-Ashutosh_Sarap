using QuotesApi.Interfaces;

namespace QuotesApi.Models;

//Aggregate root: a named, owner-scoped list of quote references
public class Collection
{
    public const int NameMinLength = 3;
    public const int NameMaxLength = 80;
    public const int MaxItems = 50;

    private readonly List<CollectionItem> _items = [];

    //Used by EF Core when materializing from the database
    private Collection()
    {
    }

    public Collection(string name, string ownerId)
    {
        if (string.IsNullOrWhiteSpace(ownerId))
        {
            throw new DomainException("OwnerId is required.");
        }

        Name = ValidateName(name);
        OwnerId = ownerId.Trim();
    }

    public int Id { get; private set; }

    public string Name { get; private set; } = string.Empty;

    public string OwnerId { get; private set; } = string.Empty;

    public IReadOnlyCollection<CollectionItem> Items => _items.AsReadOnly();

    //The clock is passed in rather than read from DateTime.UtcNow so time is controllable in tests
    public void AddItem(int quoteId, IClock clock)
    {
        if (quoteId <= 0)
        {
            throw new DomainException("QuoteId must be a positive number.");
        }

        if (_items.Any(item => item.QuoteId == quoteId))
        {
            throw new DomainException(
                $"Quote {quoteId} is already in the collection.");
        }

        if (_items.Count >= MaxItems)
        {
            throw new DomainException(
                $"A collection cannot contain more than {MaxItems} items.");
        }

        _items.Add(new CollectionItem(quoteId, clock.UtcNow.UtcDateTime));
    }

    public void RemoveItem(int quoteId)
    {
        var item = _items.FirstOrDefault(item => item.QuoteId == quoteId)
            ?? throw new DomainNotFoundException(
                $"Quote {quoteId} is not in the collection.");

        _items.Remove(item);
    }

    private static string ValidateName(string? name)
    {
        var trimmed = name?.Trim() ?? string.Empty;

        if (trimmed.Length is < NameMinLength or > NameMaxLength)
        {
            throw new DomainException(
                $"Name must be between {NameMinLength} and {NameMaxLength} characters.");
        }

        return trimmed;
    }
}
