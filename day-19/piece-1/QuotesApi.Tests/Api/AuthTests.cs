using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using QuotesApi.Auth;
using QuotesApi.Data;
using QuotesApi.Models;

namespace QuotesApi.Tests.Api;

[Collection(SqlServerCollection.Name)]
public sealed class AuthTests : IClassFixture<QuotesApiFactory>
{
    private const string Email = "auth-user@example.com";
    private const string Password = "Hello123";

    private readonly QuotesApiFactory _factory;
    private readonly HttpClient _client;

    public AuthTests(QuotesApiFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
        SeedUser();
    }

    //Stores only the BCrypt hash, exactly as a real user row would
    private void SeedUser()
    {
        using var scope = _factory.Services.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        if (dbContext.Users.Any(u => u.Email == Email))
        {
            return;
        }

        dbContext.Users.Add(new User
        {
            Email = Email,
            PasswordHash = BCrypt.Net.BCrypt.HashPassword(Password)
        });
        dbContext.SaveChanges();
    }

    private static HttpRequestMessage CreateQuoteRequest(string? token) =>
        new(HttpMethod.Post, "/api/quotes")
        {
            Content = JsonContent.Create(new { author = "Ada", text = "Hello" }),
            Headers =
            {
                Authorization = token is null
                    ? null
                    : new AuthenticationHeaderValue("Bearer", token)
            }
        };

    [Fact]
    public async Task CreateQuote_WithoutToken_Returns401()
    {
        var response = await _client.SendAsync(CreateQuoteRequest(token: null));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task CreateQuote_WithTokenFromLogin_ReturnsCreated()
    {
        var login = await _client.PostAsJsonAsync(
            "/api/auth/login",
            new { email = Email, password = Password });
        var body = await login.Content.ReadFromJsonAsync<LoginResponse>();

        var response = await _client.SendAsync(CreateQuoteRequest(body!.AccessToken));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task CreateQuote_WithExpiredToken_Returns401WithExpiredChallenge()
    {
        //Issued an hour ago with a 15-minute lifetime, so it expired 45 minutes ago
        var expiredToken = _factory.CreateAccessToken(DateTimeOffset.UtcNow.AddHours(-1));

        var response = await _client.SendAsync(CreateQuoteRequest(expiredToken));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        var challenge = Assert.Single(response.Headers.WwwAuthenticate);
        Assert.Equal("Bearer", challenge.Scheme);
        Assert.Contains("error=\"invalid_token\"", challenge.Parameter);
        Assert.Contains("expired", challenge.Parameter);
    }

    [Fact]
    public async Task GetQuotes_WithoutToken_ReturnsOk()
    {
        var response = await _client.GetAsync("/api/quotes");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Login_WithCorrectCredentials_ReturnsTokens()
    {
        var response = await _client.PostAsJsonAsync(
            "/api/auth/login",
            new { email = Email, password = Password });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = json.RootElement;
        Assert.False(string.IsNullOrEmpty(root.GetProperty("access_token").GetString()));
        Assert.False(string.IsNullOrEmpty(root.GetProperty("refresh_token").GetString()));
        Assert.Equal(900, root.GetProperty("expires_in").GetInt32());
        Assert.Equal(604800, root.GetProperty("refresh_token_expires_in").GetInt32());
    }

    private async Task<LoginResponse> LoginAsync()
    {
        var response = await _client.PostAsJsonAsync(
            "/api/auth/login",
            new { email = Email, password = Password });
        return (await response.Content.ReadFromJsonAsync<LoginResponse>())!;
    }

    private Task<HttpResponseMessage> PostRefreshTokenAsync(string route, string refreshToken) =>
        _client.PostAsJsonAsync(route, new { refresh_token = refreshToken });

    [Fact]
    public async Task Refresh_Endpoint_RotatesTokensAndRejectsTheOldOne()
    {
        var login = await LoginAsync();

        var refresh = await PostRefreshTokenAsync("/api/auth/refresh", login.RefreshToken);

        Assert.Equal(HttpStatusCode.OK, refresh.StatusCode);
        var body = (await refresh.Content.ReadFromJsonAsync<LoginResponse>())!;
        Assert.NotEqual(login.RefreshToken, body.RefreshToken);
        var create = await _client.SendAsync(CreateQuoteRequest(body.AccessToken));
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);

        var reuse = await PostRefreshTokenAsync("/api/auth/refresh", login.RefreshToken);
        Assert.Equal(HttpStatusCode.Unauthorized, reuse.StatusCode);
    }

    [Fact]
    public async Task Logout_Endpoint_RevokesTheRefreshToken()
    {
        var login = await LoginAsync();

        var logout = await PostRefreshTokenAsync("/api/auth/logout", login.RefreshToken);
        var refresh = await PostRefreshTokenAsync("/api/auth/refresh", login.RefreshToken);

        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, refresh.StatusCode);
    }

    [Fact]
    public async Task Refresh_WithTokenFromRevokedFamily_Returns401()
    {
        //A -> B is a normal rotation; presenting A again is reuse, which revokes the whole family
        var a = (await LoginAsync()).RefreshToken;
        var refreshA = await PostRefreshTokenAsync("/api/auth/refresh", a);
        Assert.Equal(HttpStatusCode.OK, refreshA.StatusCode);
        var b = (await refreshA.Content.ReadFromJsonAsync<LoginResponse>())!.RefreshToken;

        var reuseA = await PostRefreshTokenAsync("/api/auth/refresh", a);
        var refreshB = await PostRefreshTokenAsync("/api/auth/refresh", b);

        Assert.Equal(HttpStatusCode.Unauthorized, reuseA.StatusCode);
        //B was never used, but it belongs to the revoked family
        Assert.Equal(HttpStatusCode.Unauthorized, refreshB.StatusCode);
    }

    [Fact]
    public async Task Refresh_ConcurrentRequestsWithSameToken_ProduceAtMostOneValidDescendant()
    {
        var a = (await LoginAsync()).RefreshToken;

        //Really parallel requests: each one has its own DbContext and SQL Server connection
        var responses = await Task.WhenAll(
            Enumerable.Range(0, 5).Select(_ => PostRefreshTokenAsync("/api/auth/refresh", a)));

        var succeeded = responses.Where(r => r.StatusCode == HttpStatusCode.OK).ToList();
        Assert.Single(succeeded);
        Assert.All(
            responses.Except(succeeded),
            r => Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode));

        //The same token was presented more than once, which is treated as reuse:
        //even the one descendant that was issued is revoked
        var winner = (await succeeded[0].Content.ReadFromJsonAsync<LoginResponse>())!.RefreshToken;
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await PostRefreshTokenAsync("/api/auth/refresh", winner)).StatusCode);

        //The losers' inserts were rolled back: the family is exactly A and one successor
        using var scope = _factory.Services.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var hashA = RefreshTokenGenerator.Hash(a);
        var familyId = dbContext.RefreshTokens.Single(t => t.Token == hashA).FamilyId;
        var family = dbContext.RefreshTokens.Where(t => t.FamilyId == familyId).ToList();
        Assert.Equal(2, family.Count);
        Assert.All(family, t => Assert.NotNull(t.RevokedAt));
    }

    [Fact]
    public async Task Logout_OnOneDevice_KeepsTheOtherDeviceSignedIn()
    {
        var laptop = await LoginAsync();
        var phone = await LoginAsync();

        await PostRefreshTokenAsync("/api/auth/logout", laptop.RefreshToken);

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await PostRefreshTokenAsync("/api/auth/refresh", laptop.RefreshToken)).StatusCode);
        Assert.Equal(
            HttpStatusCode.OK,
            (await PostRefreshTokenAsync("/api/auth/refresh", phone.RefreshToken)).StatusCode);
    }

    [Fact]
    public async Task Login_AccessToken_CarriesIssuerAudienceAndScope()
    {
        var token = new JsonWebToken((await LoginAsync()).AccessToken);

        Assert.Equal(QuotesApiFactory.InternalIssuer, token.Issuer);
        Assert.Equal([QuotesApiFactory.InternalAudience], token.Audiences);
        Assert.Equal("quotes.write", token.GetClaim("scope").Value);
    }

    [Theory]
    [InlineData(Email, "WrongPassword")]
    [InlineData("nobody@example.com", Password)]
    public async Task Login_WithWrongCredentials_Returns401(string email, string password)
    {
        var response = await _client.PostAsJsonAsync(
            "/api/auth/login",
            new { email, password });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
