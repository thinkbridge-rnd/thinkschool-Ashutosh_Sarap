using FluentAssertions;
using QuotesApi.Models;
using Xunit;

namespace Quotes.Tests.Unit.Validation;

public class AddCollectionItemRequestTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(int.MaxValue)]
    public void Validate_PositiveQuoteId_HasNoErrors(int quoteId)
    {
        var request = new AddCollectionItemRequest { QuoteId = quoteId };

        AnnotationValidator.Validate(request).Should().BeEmpty();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(int.MinValue)]
    public void Validate_NonPositiveQuoteId_ReportsQuoteIdRange(int quoteId)
    {
        //0 is also what a missing "quoteId" in the JSON body binds to
        var request = new AddCollectionItemRequest { QuoteId = quoteId };

        AnnotationValidator.Validate(request).Should().ContainSingle()
            .Which.ErrorMessage.Should().Be("QuoteId must be a positive number.");
    }
}
