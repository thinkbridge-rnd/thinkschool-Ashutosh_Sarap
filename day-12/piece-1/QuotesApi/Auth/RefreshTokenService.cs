using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using QuotesApi.Data;
using QuotesApi.Interfaces;
using QuotesApi.Models;

namespace QuotesApi.Auth;

//Issues, rotates and revokes refresh tokens. Raw tokens are only ever returned to the
//client; the database and the logs only see hashes and ids.
public sealed class RefreshTokenService(
    AppDbContext dbContext,
    JwtTokenGenerator jwtTokenGenerator,
    IClock clock,
    IIdGenerator idGenerator,
    ILogger<RefreshTokenService> logger)
{
    //Registered with .AddSource("QuotesApi") in Program.cs, so its spans are exported
    private static readonly ActivitySource ActivitySource = new("QuotesApi");

    private DateTime UtcNow => clock.UtcNow.UtcDateTime;

    //Login: starts a new token family (one per login, i.e. per device/session)
    public async Task<LoginResponse> IssueAsync(User user, CancellationToken cancellationToken)
    {
        var familyId = idGenerator.NewId();
        var (rawToken, _) = AddToken(user.Id, familyId);

        await dbContext.SaveChangesAsync(cancellationToken);

        logger.LogInformation(
            "Started refresh token family {FamilyId} for user {UserId}",
            familyId,
            user.Id);

        return CreateResponse(user, rawToken);
    }

    //Returns null whenever the refresh must be rejected; callers answer 401
    public async Task<LoginResponse?> RefreshAsync(
        string rawToken,
        CancellationToken cancellationToken)
    {
        //Custom span: the SQL spans show the queries, this one shows which decision was made.
        //Tags carry ids and the outcome only, never the raw token.
        using var activity = ActivitySource.StartActivity("rotate-refresh-token");

        var tokenHash = RefreshTokenGenerator.Hash(rawToken);
        var stored = await dbContext.RefreshTokens
            .FirstOrDefaultAsync(t => t.Token == tokenHash, cancellationToken);

        if (stored is null)
        {
            activity?.SetTag("refresh.outcome", "unknown-token");
            logger.LogInformation("Refresh rejected: unknown token");
            return null;
        }

        activity?.SetTag("user.id", stored.UserId);
        activity?.SetTag("refresh.family_id", stored.FamilyId.ToString());

        var now = UtcNow;
        var status = stored.GetStatus(now);

        if (status == RefreshTokenStatus.Reused)
        {
            activity?.SetTag("refresh.outcome", "reuse-detected");
            await RevokeFamilyAfterReuseAsync(stored, cancellationToken);
            return null;
        }

        if (status == RefreshTokenStatus.Inactive)
        {
            activity?.SetTag("refresh.outcome", "inactive");
            logger.LogInformation(
                "Refresh rejected: token {TokenId} in family {FamilyId} is revoked or expired",
                stored.Id,
                stored.FamilyId);
            return null;
        }

        var user = await dbContext.Users
            .AsNoTracking()
            .FirstOrDefaultAsync(u => u.Id == stored.UserId, cancellationToken);

        if (user is null)
        {
            activity?.SetTag("refresh.outcome", "user-missing");
            logger.LogWarning(
                "Refresh rejected: user {UserId} of token {TokenId} no longer exists",
                stored.UserId,
                stored.Id);
            return null;
        }

        var (newRawToken, newToken) = AddToken(stored.UserId, stored.FamilyId);
        stored.ReplaceWith(newToken.Token, now);

        //One SaveChanges = one transaction: the old token's revocation and the new token's
        //insert are committed together or not at all
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            //Another request rotated this token between our read and our write.
            //The same token was presented twice, which is exactly what reuse detection is for.
            dbContext.ChangeTracker.Clear();
            activity?.SetTag("refresh.outcome", "concurrent-reuse");
            await RevokeFamilyAfterReuseAsync(stored, cancellationToken);
            return null;
        }

        activity?.SetTag("refresh.outcome", "rotated");
        logger.LogInformation(
            "Rotated refresh token {TokenId} to {NewTokenId} in family {FamilyId}",
            stored.Id,
            newToken.Id,
            stored.FamilyId);

        return CreateResponse(user, newRawToken);
    }

    //Revokes only the presented token, so other devices' families are untouched
    public async Task LogoutAsync(string rawToken, CancellationToken cancellationToken)
    {
        var tokenHash = RefreshTokenGenerator.Hash(rawToken);
        var now = UtcNow;

        var revokedCount = await dbContext.RefreshTokens
            .Where(t => t.Token == tokenHash && t.RevokedAt == null)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(t => t.RevokedAt, (DateTime?)now),
                cancellationToken);

        logger.LogInformation("Logout revoked {RevokedCount} refresh token(s)", revokedCount);
    }

    private async Task RevokeFamilyAfterReuseAsync(
        RefreshToken reused,
        CancellationToken cancellationToken)
    {
        var now = UtcNow;

        //A single UPDATE statement, so it is atomic; tokens revoked earlier keep their timestamp
        var revokedCount = await dbContext.RefreshTokens
            .Where(t => t.FamilyId == reused.FamilyId && t.RevokedAt == null)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(t => t.RevokedAt, (DateTime?)now),
                cancellationToken);

        logger.LogWarning(
            "Security event: refresh token reuse detected. Token {TokenId} of user {UserId} " +
            "was already rotated; revoked {RevokedCount} active token(s) in family {FamilyId}",
            reused.Id,
            reused.UserId,
            revokedCount,
            reused.FamilyId);
    }

    private (string RawToken, RefreshToken Entity) AddToken(int userId, Guid familyId)
    {
        var rawToken = RefreshTokenGenerator.Create();
        var entity = new RefreshToken(
            RefreshTokenGenerator.Hash(rawToken),
            userId,
            familyId,
            UtcNow.Add(RefreshTokenGenerator.Lifetime));

        dbContext.RefreshTokens.Add(entity);
        return (rawToken, entity);
    }

    private LoginResponse CreateResponse(User user, string rawRefreshToken) =>
        new(
            jwtTokenGenerator.CreateAccessToken(user),
            rawRefreshToken,
            (int)jwtTokenGenerator.AccessTokenLifetime.TotalSeconds,
            (int)RefreshTokenGenerator.Lifetime.TotalSeconds);
}
