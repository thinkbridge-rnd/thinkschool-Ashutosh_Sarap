namespace QuotesApi.Models;

//Aggregate root: a quote whose text is fixed once created
public class Quote
{
    public const int AuthorMaxLength = 100;
    public const int TextMaxLength = 1000;

    //Used by EF Core when materializing from the database
    private Quote()
    {
    }

    private Quote(string author, string content, string ownerId)
    {
        Author = author;
        Content = content;
        OwnerId = ownerId;
    }

    public int Id { get; private set; }

    public string Author { get; private set; } = string.Empty;

    //No method changes Content after creation, so the text is immutable
    public string? Content { get; private set; } = string.Empty;

    public bool IsDeleted { get; private set; }

    //Id of the user who created the quote; used to decide who may delete it
    public string OwnerId { get; private set; } = string.Empty;

    //The date and time when the quote was created
    public DateTime CreatedAt { get; private set; } = DateTime.UtcNow;

    //Throws DomainException when an invariant is violated
    public static Quote Create(string? author, string? text, string ownerId)
    {
        if (string.IsNullOrWhiteSpace(ownerId))
        {
            throw new DomainException("OwnerId is required.");
        }

        return new(
            Validate(author, nameof(Author), AuthorMaxLength),
            Validate(text, "Text", TextMaxLength),
            ownerId);
    }

    public void Delete() => IsDeleted = true;

    private static string Validate(string? value, string name, int maxLength)
    {
        var trimmed = value?.Trim() ?? string.Empty;

        if (trimmed.Length == 0 || trimmed.Length > maxLength)
        {
            throw new DomainException(
                $"{name} must be between 1 and {maxLength} characters.");
        }

        return trimmed;
    }
}
