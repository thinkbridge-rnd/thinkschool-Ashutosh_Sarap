using FluentAssertions;
using QuotesApi.Models;
using Xunit;

namespace Quotes.Tests.Unit.Validation;

public class RefreshTokenRequestTests
{
    [Fact]
    public void Validate_TokenPresent_HasNoErrors()
    {
        var request = new RefreshTokenRequest { RefreshToken = "opaque-token" };

        AnnotationValidator.Validate(request).Should().BeEmpty();
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_MissingToken_ReportsRefreshTokenRequired(string token)
    {
        var request = new RefreshTokenRequest { RefreshToken = token };

        AnnotationValidator.Validate(request).Should().ContainSingle()
            .Which.ErrorMessage.Should().Be("Refresh token is required.");
    }
}
