using FluentAssertions;
using QuotesApi.Models;
using Xunit;

namespace Quotes.Tests.Unit.Validation;

public class LoginRequestTests
{
    [Fact]
    public void Validate_EmailAndPasswordPresent_HasNoErrors()
    {
        var request = new LoginRequest { Email = "ada@example.com", Password = "secret" };

        AnnotationValidator.Validate(request).Should().BeEmpty();
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_MissingEmail_ReportsEmailRequired(string email)
    {
        var request = new LoginRequest { Email = email, Password = "secret" };

        AnnotationValidator.Validate(request).Should().ContainSingle()
            .Which.ErrorMessage.Should().Be("Email is required.");
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_MissingPassword_ReportsPasswordRequired(string password)
    {
        var request = new LoginRequest { Email = "ada@example.com", Password = password };

        AnnotationValidator.Validate(request).Should().ContainSingle()
            .Which.ErrorMessage.Should().Be("Password is required.");
    }
}
