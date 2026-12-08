namespace QuotesApi.Models;

//Server-side record of one refresh token. Only the SHA-256 hash of the token is stored.
//All tokens issued from one login share a FamilyId, so a whole chain can be revoked at once.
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

    public void ReplaceWith(string newTokenHash, DateTime utcNow)
    {
        RevokedAt = utcNow;
        ReplacedByToken = newTokenHash;
    }
}
