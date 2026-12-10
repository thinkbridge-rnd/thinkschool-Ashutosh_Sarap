using System;
using FluentAssertions;
using QuotesApi.Models;
using Xunit;

namespace Quotes.Tests.Unit.Models;

//The time passed to IsActive/GetStatus is the clock value the service reads, so fixed
//DateTime values make every expiry boundary deterministic.
public class RefreshTokenTests
{
    private static readonly DateTime Now = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    private static RefreshToken TokenExpiringAt(DateTime expiresAt) =>
        new("token-hash", userId: 1, familyId: Guid.NewGuid(), expiresAt);

    [Fact]
    public void Constructor_NewToken_IsNeitherRevokedNorReplaced()
    {
        var token = TokenExpiringAt(Now.AddDays(7));

        token.RevokedAt.Should().BeNull();
        token.ReplacedByToken.Should().BeNull();
        token.IsReplaced.Should().BeFalse();
    }

    [Fact]
    public void IsActive_OneSecondBeforeExpiry_ReturnsTrue()
    {
        var token = TokenExpiringAt(Now.AddSeconds(1));

        token.IsActive(Now).Should().BeTrue();
    }

    [Fact]
    public void IsActive_AtExactExpiryInstant_ReturnsFalse()
    {
        //Expiry is exclusive: a token is dead at the instant it expires
        var token = TokenExpiringAt(Now);

        token.IsActive(Now).Should().BeFalse();
    }

    [Fact]
    public void IsActive_AfterExpiry_ReturnsFalse()
    {
        var token = TokenExpiringAt(Now.AddSeconds(-1));

        token.IsActive(Now).Should().BeFalse();
    }

    [Fact]
    public void ReplaceWith_UnexpiredToken_RecordsRevocationTimeAndSuccessor()
    {
        var token = TokenExpiringAt(Now.AddDays(7));

        token.ReplaceWith("successor-hash", Now);

        token.RevokedAt.Should().Be(Now);
        token.ReplacedByToken.Should().Be("successor-hash");
        token.IsReplaced.Should().BeTrue();
        token.IsActive(Now).Should().BeFalse();
    }

    [Fact]
    public void GetStatus_UnexpiredUnrotatedToken_ReturnsActive()
    {
        var token = TokenExpiringAt(Now.AddDays(7));

        token.GetStatus(Now).Should().Be(RefreshTokenStatus.Active);
    }

    [Fact]
    public void GetStatus_RotatedTokenPresentedAgain_ReturnsReused()
    {
        var token = TokenExpiringAt(Now.AddDays(7));
        token.ReplaceWith("successor-hash", Now);

        token.GetStatus(Now.AddMinutes(5)).Should().Be(RefreshTokenStatus.Reused);
    }

    [Fact]
    public void GetStatus_RotatedTokenPresentedAfterItExpired_ReturnsReusedNotInactive()
    {
        //Reuse is checked before expiry: an old stolen token must still trigger family revocation
        var token = TokenExpiringAt(Now.AddDays(7));
        token.ReplaceWith("successor-hash", Now);

        token.GetStatus(Now.AddDays(8)).Should().Be(RefreshTokenStatus.Reused);
    }

    [Fact]
    public void GetStatus_ExpiredUnrotatedToken_ReturnsInactive()
    {
        var token = TokenExpiringAt(Now.AddDays(-1));

        token.GetStatus(Now).Should().Be(RefreshTokenStatus.Inactive);
    }

    [Fact]
    public void GetStatus_AtExactExpiryInstant_ReturnsInactive()
    {
        var token = TokenExpiringAt(Now);

        token.GetStatus(Now).Should().Be(RefreshTokenStatus.Inactive);
    }

    [Fact]
    public void GetStatus_OneTickBeforeExpiry_ReturnsActive()
    {
        var token = TokenExpiringAt(Now);

        token.GetStatus(Now.AddTicks(-1)).Should().Be(RefreshTokenStatus.Active);
    }
}
