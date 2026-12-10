using System.Linq;
using FluentAssertions;
using QuotesApi.Models;
using Xunit;

namespace Quotes.Tests.Unit.Validation;

public class CreateQuoteRequestTests
{
    [Fact]
    public void Validate_AuthorAndTextPresent_HasNoErrors()
    {
        var request = new CreateQuoteRequest { Author = "Ada", Text = "Some text" };

        AnnotationValidator.Validate(request).Should().BeEmpty();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_MissingAuthor_ReportsAuthorRequired(string? author)
    {
        var request = new CreateQuoteRequest { Author = author!, Text = "Some text" };

        var error = AnnotationValidator.Validate(request).Should().ContainSingle().Subject;
        error.ErrorMessage.Should().Be("Author is required.");
        error.MemberNames.Should().Equal("Author");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_MissingText_ReportsTextRequired(string? text)
    {
        var request = new CreateQuoteRequest { Author = "Ada", Text = text! };

        var error = AnnotationValidator.Validate(request).Should().ContainSingle().Subject;
        error.ErrorMessage.Should().Be("Text is required.");
        error.MemberNames.Should().Equal("Text");
    }

    [Fact]
    public void Validate_AuthorAndTextBothMissing_ReportsBothErrors()
    {
        var request = new CreateQuoteRequest();

        AnnotationValidator.Validate(request).Select(e => e.ErrorMessage)
            .Should().BeEquivalentTo("Author is required.", "Text is required.");
    }

    [Fact]
    public void Validate_AuthorAndTextAtMaxLength_HasNoErrors()
    {
        var request = new CreateQuoteRequest
        {
            Author = new string('a', Quote.AuthorMaxLength),
            Text = new string('t', Quote.TextMaxLength)
        };

        AnnotationValidator.Validate(request).Should().BeEmpty();
    }

    [Fact]
    public void Validate_AuthorOneCharacterOverMaxLength_ReportsAuthorLength()
    {
        var request = new CreateQuoteRequest { Author = new string('a', Quote.AuthorMaxLength + 1), Text = "Some text" };

        AnnotationValidator.Validate(request).Should().ContainSingle()
            .Which.MemberNames.Should().Equal("Author");
    }

    [Fact]
    public void Validate_TextOneCharacterOverMaxLength_ReportsTextLength()
    {
        var request = new CreateQuoteRequest { Author = "Ada", Text = new string('t', Quote.TextMaxLength + 1) };

        AnnotationValidator.Validate(request).Should().ContainSingle()
            .Which.MemberNames.Should().Equal("Text");
    }

    [Fact]
    public void Validate_AuthorOverMaxLengthOnlyBecauseOfSurroundingSpaces_ReportsAuthorLength()
    {
        //Unlike Quote.Create, [StringLength] counts the raw value including padding,
        //so this request is rejected with 400 before the domain would have trimmed it
        var request = new CreateQuoteRequest
        {
            Author = " " + new string('a', Quote.AuthorMaxLength) + " ",
            Text = "Some text"
        };

        AnnotationValidator.Validate(request).Should().ContainSingle()
            .Which.MemberNames.Should().Equal("Author");
    }
}
