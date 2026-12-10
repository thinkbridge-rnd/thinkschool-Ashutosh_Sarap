using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using QuotesApi.Models;

namespace QuotesApi.Tests.Api;

//Every token here goes through the real SmartJwt -> InternalJwt / EntraJwt validation with real
//cryptography (HMAC-SHA256 for internal tokens, RSA-SHA256 for Entra tokens). Only the Entra
//signing key and tenant are test-controlled (see QuotesApiFactory).
//POST /api/quotes is the probe: 201 = authenticated and authorized, 403 = authenticated but
//missing the permission, 401 = token rejected.
[Collection(SqlServerCollection.Name)]
public sealed class JwtValidationTests : IClassFixture<QuotesApiFactory>
{
    private readonly QuotesApiFactory _factory;
    private readonly HttpClient _client;

    public JwtValidationTests(QuotesApiFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    private Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, string token, object? body = null) =>
        _client.SendAsync(new HttpRequestMessage(method, url)
        {
            Content = body is null ? null : JsonContent.Create(body),
            Headers = { Authorization = new AuthenticationHeaderValue("Bearer", token) }
        });

    private async Task<HttpStatusCode> CreateQuoteStatusAsync(string token) =>
        (await SendAsync(HttpMethod.Post, "/api/quotes", token, new { author = "Ada", text = "Hello" })).StatusCode;

    // ---- Internal (self-issued) tokens ----

    [Fact]
    public async Task Internal_ValidTokenWithScope_IsAccepted()
    {
        var token = _factory.CreateAccessToken("alice", withWriteScope: true);

        Assert.Equal(HttpStatusCode.Created, await CreateQuoteStatusAsync(token));
    }

    [Fact]
    public async Task Internal_WrongIssuer_Returns401()
    {
        var token = _factory.CreateInternalToken(
            "alice", new() { ["scope"] = "quotes.write" }, issuer: "some-other-service");

        Assert.Equal(HttpStatusCode.Unauthorized, await CreateQuoteStatusAsync(token));
    }

    [Fact]
    public async Task Internal_WrongAudience_Returns401()
    {
        var token = _factory.CreateInternalToken(
            "alice", new() { ["scope"] = "quotes.write" }, audience: "some-other-api");

        Assert.Equal(HttpStatusCode.Unauthorized, await CreateQuoteStatusAsync(token));
    }

    [Fact]
    public async Task Internal_UnsignedToken_Returns401()
    {
        //alg "none": the payload is perfect but nothing proves who wrote it
        var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = QuotesApiFactory.InternalIssuer,
            Audience = QuotesApiFactory.InternalAudience,
            Claims = new Dictionary<string, object> { ["sub"] = "alice", ["scope"] = "quotes.write" },
            Expires = DateTime.UtcNow.AddMinutes(10)
        });

        Assert.Equal(HttpStatusCode.Unauthorized, await CreateQuoteStatusAsync(token));
    }

    [Fact]
    public async Task MalformedToken_Returns401()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, await CreateQuoteStatusAsync("not-a-jwt"));
    }

    [Fact]
    public async Task Internal_ScpClaimInsteadOfScope_Returns403()
    {
        //Our own tokens carry permissions in "scope"; an "scp" claim in them grants nothing
        var token = _factory.CreateInternalToken("alice", new() { ["scp"] = "quotes.write" });

        Assert.Equal(HttpStatusCode.Forbidden, await CreateQuoteStatusAsync(token));
    }

    [Fact]
    public async Task HmacTokenClaimingEntraIssuer_Returns401()
    {
        //Signed with the real internal key but claiming to come from Microsoft: SmartJwt sends it to
        //EntraJwt, which only accepts RS256 signatures from the tenant's keys, so it is rejected.
        var token = _factory.CreateInternalToken(
            "alice",
            new() { ["scp"] = "quotes.write" },
            issuer: QuotesApiFactory.EntraIssuer,
            audience: QuotesApiFactory.EntraAudience);

        Assert.Equal(HttpStatusCode.Unauthorized, await CreateQuoteStatusAsync(token));
    }

    // ---- Entra tokens (controlled test tenant and key) ----

    [Fact]
    public async Task Entra_AccessTokenWithWriteScope_IsAccepted()
    {
        var token = _factory.CreateEntraToken("entra-alice", scp: "quotes.write");

        Assert.Equal(HttpStatusCode.Created, await CreateQuoteStatusAsync(token));
    }

    [Fact]
    public async Task Entra_TokenWithSeveralScopes_SatisfiesEachScopePolicy()
    {
        //Entra puts all granted scopes in one space-separated "scp" value
        var token = _factory.CreateEntraToken("entra-alice", scp: "access_as_user quotes.write");

        var create = await SendAsync(HttpMethod.Post, "/api/quotes", token, new { author = "Ada", text = "Hi" });
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);

        var id = (await create.Content.ReadFromJsonAsync<QuoteResponse>())!.Id;
        var get = await SendAsync(HttpMethod.Get, $"/api/quotes/{id}", token);
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
    }

    [Fact]
    public async Task Entra_AccessTokenWithoutWriteScope_Returns403()
    {
        var token = _factory.CreateEntraToken("entra-alice", scp: "access_as_user");

        Assert.Equal(HttpStatusCode.Forbidden, await CreateQuoteStatusAsync(token));
    }

    [Fact]
    public async Task Entra_ScopeClaimInsteadOfScp_Returns403()
    {
        //Entra tokens carry permissions in "scp"; a "scope" claim in them grants nothing
        var token = _factory.CreateEntraToken(
            "entra-alice", scp: "access_as_user", claims: new() { ["scope"] = "quotes.write" });

        Assert.Equal(HttpStatusCode.Forbidden, await CreateQuoteStatusAsync(token));
    }

    [Fact]
    public async Task Entra_IdToken_Returns401()
    {
        //Same issuer, audience and key as a valid access token, but no "scp"/"roles": an ID token
        var token = _factory.CreateEntraToken(
            "entra-alice", scp: null, claims: new() { ["nonce"] = "abc", ["email"] = "a@example.com" });

        Assert.Equal(HttpStatusCode.Unauthorized, await CreateQuoteStatusAsync(token));

        var get = await SendAsync(HttpMethod.Get, "/api/quotes/1", token);
        Assert.Equal(HttpStatusCode.Unauthorized, get.StatusCode);
    }

    [Fact]
    public async Task Entra_WrongAudience_Returns401()
    {
        var token = _factory.CreateEntraToken(
            "entra-alice", scp: "quotes.write", audience: "33333333-3333-3333-3333-333333333333");

        Assert.Equal(HttpStatusCode.Unauthorized, await CreateQuoteStatusAsync(token));
    }

    [Fact]
    public async Task Entra_OtherTenantIssuer_Returns401()
    {
        //Looks like Microsoft (so SmartJwt picks EntraJwt), but it is not our tenant
        var token = _factory.CreateEntraToken(
            "entra-alice",
            scp: "quotes.write",
            issuer: "https://login.microsoftonline.com/99999999-9999-9999-9999-999999999999/v2.0");

        Assert.Equal(HttpStatusCode.Unauthorized, await CreateQuoteStatusAsync(token));
    }

    [Fact]
    public async Task Entra_SignedWithUnknownKey_Returns401()
    {
        var token = _factory.CreateEntraToken(
            "entra-alice", scp: "quotes.write", key: new RsaSecurityKey(RSA.Create(2048)) { KeyId = "attacker" });

        Assert.Equal(HttpStatusCode.Unauthorized, await CreateQuoteStatusAsync(token));
    }

    [Fact]
    public async Task Entra_ExpiredToken_Returns401()
    {
        //Issued an hour ago with a 10-minute lifetime; well past the default 5-minute clock skew
        var token = _factory.CreateEntraToken(
            "entra-alice", scp: "quotes.write", issuedAt: DateTime.UtcNow.AddHours(-1));

        Assert.Equal(HttpStatusCode.Unauthorized, await CreateQuoteStatusAsync(token));
    }

    [Fact]
    public async Task Entra_User_OwnsAndCanDeleteTheirQuote_ButNotAnotherUsers()
    {
        var alice = _factory.CreateEntraToken("entra-alice", scp: "quotes.write");
        var bob = _factory.CreateEntraToken("entra-bob", scp: "quotes.write");

        var create = await SendAsync(HttpMethod.Post, "/api/quotes", alice, new { author = "Ada", text = "Mine" });
        var id = (await create.Content.ReadFromJsonAsync<QuoteResponse>())!.Id;

        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(HttpMethod.Delete, $"/api/quotes/{id}", bob)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(HttpMethod.Delete, $"/api/quotes/{id}", alice)).StatusCode);
    }
}
