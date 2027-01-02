namespace QuotesApi.Models;

public enum RefreshTokenStatus
{
    //Usable: may be rotated
    Active,

    //Already rotated and presented again: revoke the whole family
    Reused,

    //Expired, or revoked by logout or family revocation: reject without alarm
    Inactive
}


public class RefreshToken
{
    //Used by EF Core when materializing from the database
    private RefreshToken()
    {
    }

    public RefreshToken(string tokenHash, int userId, Guid familyId, DateTime expiresAt)
    {
        Token = tokenHash;
        UserId = userId;
        FamilyId = familyId;
        ExpiresAt = expiresAt;
    }

    public int Id { get; private set; }

    //Hash of the token, never the raw value
    public string Token { get; private set; } = string.Empty;

    public int UserId { get; private set; }

    public Guid FamilyId { get; private set; }

    public DateTime ExpiresAt { get; private set; }

    public DateTime? RevokedAt { get; private set; }

    //Hash of the token that replaced this one during rotation
    public string? ReplacedByToken { get; private set; }

    //Only rotation sets a successor; logout and family revocation do not.
    //So presenting a replaced token means it was used twice: reuse.
    public bool IsReplaced => ReplacedByToken is not null;

    public bool IsActive(DateTime utcNow) => RevokedAt is null && ExpiresAt > utcNow;

    //Decides what presenting this token means. Reuse is checked before expiry on purpose:
    //an already-rotated token is a theft signal even if it has also expired.
    public RefreshTokenStatus GetStatus(DateTime utcNow) =>
        IsReplaced ? RefreshTokenStatus.Reused
        : IsActive(utcNow) ? RefreshTokenStatus.Active
        : RefreshTokenStatus.Inactive;

    public void ReplaceWith(string newTokenHash, DateTime utcNow)
    {
        RevokedAt = utcNow;
        ReplacedByToken = newTokenHash;
    }
}
