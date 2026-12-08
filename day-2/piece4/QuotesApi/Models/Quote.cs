namespace QuotesApi.Models;

//Aggregate root: a quote whose text is fixed once created
public class Quote
{
    public const int AuthorMaxLength = 200;
    public const int TextMaxLength = 1000;

    //Used by EF Core when materializing from the database
    private Quote()
    {
    }

    private Quote(string author, string content)
    {
        Author = author;
        Content = content;
    }

    public int Id { get; private set; }

    public string Author { get; private set; } = string.Empty;

    //No method changes Content after creation, so the text is immutable
    public string? Content { get; private set; } = string.Empty;

    public bool IsDeleted { get; private set; }

    //Throws DomainException when an invariant is violated
    public static Quote Create(string? author, string? text) =>
        new(
            Validate(author, nameof(Author), AuthorMaxLength),
            Validate(text, "Text", TextMaxLength));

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
