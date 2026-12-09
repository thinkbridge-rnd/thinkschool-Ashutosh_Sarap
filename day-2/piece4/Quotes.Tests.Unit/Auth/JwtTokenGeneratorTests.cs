using System;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.IdentityModel.Tokens.Jwt;
using System.Linq;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using NSubstitute;
using QuotesApi.Auth;
using QuotesApi.Interfaces;
using QuotesApi.Models;
using Xunit;

namespace Quotes.Tests.Unit.Auth;

public class JwtTokenGeneratorTests
{
    private const string Issuer = "quotes-api-test";
    private const string Audience = "quotes-api-test";

    //32 fixed bytes: deterministic and clearly not a real secret
    private static readonly string Key =
        Convert.ToBase64String(Enumerable.Range(0, 32).Select(i => (byte)i).ToArray());

    private static readonly DateTimeOffset Now = new(2026, 3, 4, 5, 6, 7, TimeSpan.Zero);

    private static readonly User Ada = new() { Id = 42, Email = "ada@example.com", PasswordHash = "unused" };

    private readonly IClock _clock = Substitute.For<IClock>();

    public JwtTokenGeneratorTests() => _clock.UtcNow.Returns(Now);

    private static IConfiguration Configuration(string? missingKey = null)
    {
        var values = new Dictionary<string, string?>
        {
            ["Jwt:Key"] = Key,
            ["Jwt:Issuer"] = Issuer,
            ["Jwt:Audience"] = Audience
        };
        if (missingKey is not null)
        {
            values.Remove(missingKey);
        }

        return new ConfigurationBuilder().AddInMemoryCollection(values).Build();
    }

    private JwtTokenGenerator Generator() => new(Configuration(), _clock);

    private static JwtSecurityToken Read(string token) => new JwtSecurityTokenHandler().ReadJwtToken(token);

    [Fact]
    public void CreateAccessToken_FixedClock_StampsIssuedAtNotBeforeAndExpiryFromClock()
    {
        var token = Read(Generator().CreateAccessToken(Ada));

        token.IssuedAt.Should().Be(Now.UtcDateTime);
        token.ValidFrom.Should().Be(Now.UtcDateTime);
        token.ValidTo.Should().Be(Now.UtcDateTime.AddMinutes(15));
    }

    [Fact]
    public void CreateAccessToken_ClockAdvancesBetweenCalls_EachTokenUsesTheCurrentTime()
    {
        //The clock is read per token, not once when the generator is created
        _clock.UtcNow.Returns(Now, Now.AddMinutes(10));
        var generator = Generator();

        var first = Read(generator.CreateAccessToken(Ada));
        var second = Read(generator.CreateAccessToken(Ada));

        second.ValidTo.Should().Be(first.ValidTo.AddMinutes(10));
    }

    [Fact]
    public void CreateAccessToken_ValidUser_ContainsSubjectEmailScopeIssuerAndAudience()
    {
        var token = Read(Generator().CreateAccessToken(Ada));

        token.Subject.Should().Be("42");
        token.Claims.Should().ContainSingle(c => c.Type == "email").Which.Value.Should().Be("ada@example.com");
        token.Claims.Should().ContainSingle(c => c.Type == "scope").Which.Value.Should().Be("quotes.write");
        token.Issuer.Should().Be(Issuer);
        token.Audiences.Should().Equal(Audience);
    }

    [Fact]
    public async Task CreateAccessToken_ValidatedWithConfiguredKey_HasValidHmacSha256Signature()
    {
        var token = Generator().CreateAccessToken(Ada);

        var result = await new JsonWebTokenHandler().ValidateTokenAsync(token, new TokenValidationParameters
        {
            IssuerSigningKey = JwtTokenGenerator.CreateSigningKey(Key),
            ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
            ValidIssuer = Issuer,
            ValidAudience = Audience,
            //Lifetime is checked against the real system time by the library; the fixed clock
            //puts this token in 2026, so lifetime is asserted separately above
            ValidateLifetime = false
        });

        result.IsValid.Should().BeTrue();
    }

    [Theory]
    [InlineData("Jwt:Key", "JWT key is missing")]
    [InlineData("Jwt:Issuer", "JWT issuer is missing")]
    [InlineData("Jwt:Audience", "JWT audience is missing")]
    public void Constructor_MissingConfigurationValue_ThrowsInvalidOperationException(string missingKey, string message)
    {
        var act = () => new JwtTokenGenerator(Configuration(missingKey), _clock);

        act.Should().Throw<InvalidOperationException>().WithMessage(message);
    }

    [Fact]
    public void CreateSigningKey_KeyOf31Bytes_ThrowsInvalidOperationException()
    {
        var shortKey = System.Convert.ToBase64String(new byte[31]);

        var act = () => JwtTokenGenerator.CreateSigningKey(shortKey);

        act.Should().Throw<InvalidOperationException>().WithMessage("JWT key must be at least 32 bytes.");
    }

    [Fact]
    public void CreateSigningKey_KeyOfExactly32Bytes_ReturnsKeyWithThoseBytes()
    {
        var key = JwtTokenGenerator.CreateSigningKey(Key);

        key.Key.Should().Equal(Convert.FromBase64String(Key));
    }
}
