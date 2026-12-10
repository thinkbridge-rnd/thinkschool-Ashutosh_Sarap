using FluentAssertions;
using QuotesApi.Models;
using Xunit;

namespace Quotes.Tests.Unit.Models;

public class QuoteTests
{
    private const string Owner = "user-1";

    [Fact]
    public void Create_ValidInput_TrimsAuthorAndTextAndSetsOwner()
    {
        var quote = Quote.Create("  Ada Lovelace ", "\tThat brain of mine is something more than merely mortal.\n", Owner);

        quote.Author.Should().Be("Ada Lovelace");
        quote.Content.Should().Be("That brain of mine is something more than merely mortal.");
        quote.OwnerId.Should().Be(Owner);
        quote.IsDeleted.Should().BeFalse();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_MissingAuthor_ThrowsDomainException(string? author)
    {
        var act = () => Quote.Create(author, "Some text", Owner);

        act.Should().ThrowExactly<DomainException>()
            .WithMessage("Author must be between 1 and 200 characters.");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \t\n ")]
    public void Create_MissingText_ThrowsDomainException(string? text)
    {
        var act = () => Quote.Create("Ada", text, Owner);

        act.Should().ThrowExactly<DomainException>()
            .WithMessage("Text must be between 1 and 1000 characters.");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_MissingOwnerId_ThrowsDomainException(string? ownerId)
    {
        var act = () => Quote.Create("Ada", "Some text", ownerId!);

        act.Should().ThrowExactly<DomainException>().WithMessage("OwnerId is required.");
    }

    [Fact]
    public void Create_AuthorAtMaxLength_Succeeds()
    {
        var author = new string('a', Quote.AuthorMaxLength);

        var quote = Quote.Create(author, "Some text", Owner);

        quote.Author.Should().HaveLength(Quote.AuthorMaxLength);
    }

    [Fact]
    public void Create_AuthorOneCharacterOverMaxLength_ThrowsDomainException()
    {
        var author = new string('a', Quote.AuthorMaxLength + 1);

        var act = () => Quote.Create(author, "Some text", Owner);

        act.Should().ThrowExactly<DomainException>()
            .WithMessage("Author must be between 1 and 200 characters.");
    }

    [Fact]
    public void Create_TextAtMaxLength_Succeeds()
    {
        var text = new string('t', Quote.TextMaxLength);

        var quote = Quote.Create("Ada", text, Owner);

        quote.Content.Should().HaveLength(Quote.TextMaxLength);
    }

    [Fact]
    public void Create_TextOneCharacterOverMaxLength_ThrowsDomainException()
    {
        var text = new string('t', Quote.TextMaxLength + 1);

        var act = () => Quote.Create("Ada", text, Owner);

        act.Should().ThrowExactly<DomainException>()
            .WithMessage("Text must be between 1 and 1000 characters.");
    }

    [Fact]
    public void Create_AuthorOverMaxLengthOnlyBecauseOfSurroundingSpaces_Succeeds()
    {
        //The limit applies to the trimmed value, so padding does not count
        var author = "  " + new string('a', Quote.AuthorMaxLength) + "  ";

        var quote = Quote.Create(author, "Some text", Owner);

        quote.Author.Should().Be(new string('a', Quote.AuthorMaxLength));
    }

    [Fact]
    public void Delete_ActiveQuote_MarksQuoteAsDeleted()
    {
        var quote = Quote.Create("Ada", "Some text", Owner);

        quote.Delete();

        quote.IsDeleted.Should().BeTrue();
    }
}
