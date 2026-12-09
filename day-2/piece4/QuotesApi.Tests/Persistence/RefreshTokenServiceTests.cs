using System.Data.Common;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using QuotesApi.Auth;
using QuotesApi.Data;
using QuotesApi.InterfaceImplementation;
using QuotesApi.Models;
using QuotesApi.Tests.Fakes;

namespace QuotesApi.Tests.Persistence;

//Runs RefreshTokenService against real SQL Server (with the real migrations) and a controllable clock
[Collection(SqlServerCollection.Name)]
public sealed class RefreshTokenServiceTests : IDisposable
{
    private readonly SqlServerTestDatabase _database;
    private readonly CancellationToken _ct = CancellationToken.None;
    private readonly FakeClock _clock = new(new DateTimeOffset(2001, 2, 3, 4, 5, 6, TimeSpan.Zero));
    private readonly ListLogger<RefreshTokenService> _logger = new();
    private readonly IConfiguration _configuration = new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Jwt:Key"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
            ["Jwt:Issuer"] = "quotes-api-test",
            ["Jwt:Audience"] = "quotes-api-test"
        })
        .Build();
    private readonly User _user;

    public RefreshTokenServiceTests(SqlServerContainerFixture sqlServer)
    {
        _database = new SqlServerTestDatabase(sqlServer.ConnectionString);
        using var context = _database.CreateContext();
        _user = new User { Email = "user@example.com", PasswordHash = "unused" };
        context.Users.Add(_user);
        context.SaveChanges();
    }

    public void Dispose() => _database.Dispose();

    private RefreshTokenService Service(AppDbContext context) =>
        new(context, new JwtTokenGenerator(_configuration, _clock), _clock, new GuidIdGenerator(), _logger);

    //Each call uses a fresh context, like separate HTTP requests do
    private async Task<LoginResponse> LoginAsync()
    {
        await using var context = _database.CreateContext();
        return await Service(context).IssueAsync(_user, _ct);
    }

    private async Task<LoginResponse?> RefreshAsync(string refreshToken)
    {
        await using var context = _database.CreateContext();
        return await Service(context).RefreshAsync(refreshToken, _ct);
    }

    private async Task<RefreshToken> FindAsync(string rawToken)
    {
        await using var context = _database.CreateContext();
        var hash = RefreshTokenGenerator.Hash(rawToken);
        return await context.RefreshTokens.AsNoTracking().SingleAsync(t => t.Token == hash, _ct);
    }

    private async Task<List<RefreshToken>> FamilyAsync(Guid familyId)
    {
        await using var context = _database.CreateContext();
        return await context.RefreshTokens.AsNoTracking()
            .Where(t => t.FamilyId == familyId)
            .ToListAsync(_ct);
    }

    private IEnumerable<string> Warnings =>
        _logger.Entries.Where(e => e.Level == LogLevel.Warning).Select(e => e.Message);

    [Fact]
    public async Task Login_StoresOnlyTheHashOfTheRefreshToken()
    {
        var login = await LoginAsync();

        var stored = await FindAsync(login.RefreshToken);
        Assert.NotEqual(login.RefreshToken, stored.Token);
        Assert.Equal(RefreshTokenGenerator.Hash(login.RefreshToken), stored.Token);
        Assert.Equal(_clock.UtcNow.UtcDateTime.AddDays(7), stored.ExpiresAt);
        Assert.Null(stored.RevokedAt);
    }

    [Fact]
    public async Task Refresh_ValidToken_ReturnsNewTokenPairInSameFamily()
    {
        var login = await LoginAsync();

        var refreshed = await RefreshAsync(login.RefreshToken);

        Assert.NotNull(refreshed);
        Assert.False(string.IsNullOrEmpty(refreshed.AccessToken));
        Assert.NotEqual(login.RefreshToken, refreshed.RefreshToken);
        Assert.Equal(900, refreshed.ExpiresIn);
        Assert.Equal(604800, refreshed.RefreshTokenExpiresIn);
        var oldToken = await FindAsync(login.RefreshToken);
        var newToken = await FindAsync(refreshed.RefreshToken);
        Assert.Equal(oldToken.FamilyId, newToken.FamilyId);
        Assert.True(newToken.IsActive(_clock.UtcNow.UtcDateTime));
    }

    [Fact]
    public async Task Refresh_ValidToken_RevokesOldTokenAndRecordsItsReplacement()
    {
        var login = await LoginAsync();

        var refreshed = await RefreshAsync(login.RefreshToken);

        var oldToken = await FindAsync(login.RefreshToken);
        Assert.Equal(_clock.UtcNow.UtcDateTime, oldToken.RevokedAt);
        Assert.Equal(RefreshTokenGenerator.Hash(refreshed!.RefreshToken), oldToken.ReplacedByToken);
    }

    [Fact]
    public async Task Refresh_ExpiredToken_IsRejected()
    {
        var login = await LoginAsync();
        _clock.Advance(TimeSpan.FromDays(7));

        var refreshed = await RefreshAsync(login.RefreshToken);

        Assert.Null(refreshed);
        Assert.Empty(Warnings);
    }

    [Fact]
    public async Task Refresh_UnknownToken_IsRejected()
    {
        await LoginAsync();

        var refreshed = await RefreshAsync(RefreshTokenGenerator.Create());

        Assert.Null(refreshed);
        Assert.Empty(Warnings);
    }

    [Fact]
    public async Task Refresh_LoggedOutToken_IsRejectedWithoutReuseAlarm()
    {
        var login = await LoginAsync();
        await using (var context = _database.CreateContext())
        {
            await Service(context).LogoutAsync(login.RefreshToken, _ct);
        }

        var refreshed = await RefreshAsync(login.RefreshToken);

        Assert.Null(refreshed);
        //Revoked by logout, not by rotation: rejected, but not treated as theft
        Assert.Null((await FindAsync(login.RefreshToken)).ReplacedByToken);
        Assert.Empty(Warnings);
    }

    [Fact]
    public async Task Logout_RevokesOnlyThatSession()
    {
        var laptop = await LoginAsync();
        var phone = await LoginAsync();

        await using (var context = _database.CreateContext())
        {
            await Service(context).LogoutAsync(laptop.RefreshToken, _ct);
        }

        Assert.NotNull((await FindAsync(laptop.RefreshToken)).RevokedAt);
        Assert.NotNull(await RefreshAsync(phone.RefreshToken));
    }

    [Fact]
    public async Task ReuseDetection_KillsTheWholeChain_AndLeavesOtherFamiliesAlone()
    {
        //Family A: R1 -> R2 -> R3. Family B: a second login by the same user (another device).
        var r1 = (await LoginAsync()).RefreshToken;
        var otherDevice = (await LoginAsync()).RefreshToken;
        _clock.Advance(TimeSpan.FromMinutes(20));
        var r2 = (await RefreshAsync(r1))!.RefreshToken;
        _clock.Advance(TimeSpan.FromMinutes(20));
        var r3 = (await RefreshAsync(r2))!.RefreshToken;

        var familyId = (await FindAsync(r1)).FamilyId;
        Assert.Equal(RefreshTokenGenerator.Hash(r2), (await FindAsync(r1)).ReplacedByToken);
        Assert.Equal(RefreshTokenGenerator.Hash(r3), (await FindAsync(r2)).ReplacedByToken);
        Assert.Null((await FindAsync(r3)).RevokedAt);

        //An attacker who stole R1 presents it again
        _clock.Advance(TimeSpan.FromMinutes(5));
        var reuse = await RefreshAsync(r1);

        Assert.Null(reuse);

        //Every token in the family is revoked, including R3, which was still active
        var family = await FamilyAsync(familyId);
        Assert.Equal(3, family.Count);
        Assert.All(family, token => Assert.NotNull(token.RevokedAt));
        Assert.Equal(_clock.UtcNow.UtcDateTime, (await FindAsync(r3)).RevokedAt);

        //So the legitimate holder of R3 cannot refresh either and must log in again
        Assert.Null(await RefreshAsync(r3));

        //A security event was logged, without any raw token in it
        var warning = Assert.Single(Warnings);
        Assert.Contains("reuse detected", warning);
        Assert.Contains(familyId.ToString(), warning);
        Assert.All(_logger.Entries, entry =>
        {
            Assert.DoesNotContain(r1, entry.Message);
            Assert.DoesNotContain(r2, entry.Message);
            Assert.DoesNotContain(r3, entry.Message);
        });

        //The user's other device is unaffected
        Assert.NotNull(await RefreshAsync(otherDevice));
    }

    [Fact]
    public async Task Refresh_ConcurrentUseOfSameToken_ProducesOnlyOneReplacement()
    {
        var r1 = (await LoginAsync()).RefreshToken;
        LoginResponse? winner = null;

        //The "racer" reads R1 as active, then, just before it saves, another request
        //rotates R1 first. This reproduces two refreshes arriving at the same time.
        var interceptor = new BeforeFirstSaveInterceptor(async () => winner = await RefreshAsync(r1));
        await using var racerContext = new AppDbContext(
            new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlServer(_database.ConnectionString)
                .AddInterceptors(interceptor)
                .Options);

        var racer = await Service(racerContext).RefreshAsync(r1, _ct);

        Assert.NotNull(winner);
        Assert.Null(racer);

        //The racer's new token was rolled back: R1 has exactly one successor
        var family = await FamilyAsync((await FindAsync(r1)).FamilyId);
        Assert.Equal(2, family.Count);
        Assert.Equal(RefreshTokenGenerator.Hash(winner.RefreshToken), (await FindAsync(r1)).ReplacedByToken);

        //Presenting the same token twice is reuse, so the family is revoked
        Assert.All(family, token => Assert.NotNull(token.RevokedAt));
        Assert.Single(Warnings);
    }

    [Fact]
    public async Task Refresh_ReusedTokenThatHasAlsoExpired_StillRevokesTheFamily()
    {
        var r1 = (await LoginAsync()).RefreshToken;
        var r2 = (await RefreshAsync(r1))!.RefreshToken;
        _clock.Advance(TimeSpan.FromDays(8));

        Assert.Null(await RefreshAsync(r1));

        //Reuse is checked before expiry, so this is still reported and the family revoked
        Assert.NotNull((await FindAsync(r2)).RevokedAt);
        Assert.Contains(Warnings, w => w.Contains("reuse detected"));
    }

    [Fact]
    public async Task Refresh_DatabaseFailsDuringRotation_LeavesTheOldTokenUsable()
    {
        var r1 = (await LoginAsync()).RefreshToken;

        //The UPDATE of R1 and the INSERT of R2 have run inside the transaction; the commit then fails
        await using (var failingContext = new AppDbContext(
            new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlServer(_database.ConnectionString)
                .AddInterceptors(new FailingCommitInterceptor())
                .Options))
        {
            await Assert.ThrowsAsync<InvalidOperationException>(
                () => Service(failingContext).RefreshAsync(r1, _ct));
        }

        //Rolled back: R1 is untouched and no successor was stored
        var stored = await FindAsync(r1);
        Assert.Null(stored.RevokedAt);
        Assert.Null(stored.ReplacedByToken);
        Assert.Single(await FamilyAsync(stored.FamilyId));

        //So the client can simply retry with the same token
        Assert.NotNull(await RefreshAsync(r1));
    }

    [Fact]
    public async Task Refresh_AfterUserIsDeleted_IsRejected()
    {
        var r1 = (await LoginAsync()).RefreshToken;
        await using (var context = _database.CreateContext())
        {
            context.Users.Remove(context.Users.Single(u => u.Id == _user.Id));
            await context.SaveChangesAsync(_ct);
        }

        Assert.Null(await RefreshAsync(r1));
    }

    private sealed class FailingCommitInterceptor : DbTransactionInterceptor
    {
        public override ValueTask<InterceptionResult> TransactionCommittingAsync(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result,
            CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Simulated database failure during commit");
    }

    private sealed class BeforeFirstSaveInterceptor(Func<Task> beforeSave) : SaveChangesInterceptor
    {
        private Func<Task>? _beforeSave = beforeSave;

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            var action = Interlocked.Exchange(ref _beforeSave, null);
            if (action is not null)
            {
                await action();
            }

            return result;
        }
    }
}
