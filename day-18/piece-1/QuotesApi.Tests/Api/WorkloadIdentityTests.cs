using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using QuotesApi.Auth;
using QuotesApi.Models;

namespace QuotesApi.Tests.Api;

//The API as it runs in Azure: every /api request needs quotes-bff's token in Authorization, and the
//user's token arrives in X-User-Authorization. Neither can stand in for the other.
[Collection(SqlServerCollection.Name)]
public sealed class WorkloadIdentityTests : IClassFixture<QuotesApiFactory>
{
    private readonly QuotesApiFactory _tokens;
    private readonly WebApplicationFactory<Program> _factory;
    private readonly HttpClient _client;

    public WorkloadIdentityTests(QuotesApiFactory factory)
    {
        _tokens = factory;
        _factory = factory.WithWebHostBuilder(web => web.UseSetting(WorkloadIdentity.RequiredSetting, "true"));
        _client = _factory.CreateClient();
    }

    private string ProxyToken(
        string role = WorkloadIdentity.ProxyRole,
        string? scp = null,
        string audience = QuotesApiFactory.EntraAudience,
        SecurityKey? key = null,
        DateTime? issuedAt = null) =>
        _tokens.CreateEntraToken(
            "bff-principal", scp, new() { ["roles"] = new[] { role } }, audience: audience, key: key, issuedAt: issuedAt);

    //WithWebHostBuilder starts a second app with its own random Jwt:Key, so sign with that one
    private string UserToken(string userId, bool withWriteScope = true) =>
        _tokens.CreateInternalToken(
            userId,
            withWriteScope ? new() { ["scope"] = ScopeAuthorization.QuotesWrite } : null,
            key: JwtTokenGenerator.CreateSigningKey(
                _factory.Services.GetRequiredService<IConfiguration>()["Jwt:Key"]!));

    private Task<HttpResponseMessage> SendAsync(
        HttpMethod method, string url, string? workload, string? user = null, object? body = null)
    {
        var request = new HttpRequestMessage(method, url)
        {
            Content = body is null ? null : JsonContent.Create(body)
        };
        if (workload is not null) request.Headers.Add("Authorization", $"Bearer {workload}");
        if (user is not null) request.Headers.Add(WorkloadIdentity.UserTokenHeader, $"Bearer {user}");
        return _client.SendAsync(request);
    }

    private static void AssertWorkloadRejected(HttpStatusCode expected, HttpResponseMessage response)
    {
        Assert.Equal(expected, response.StatusCode);
        Assert.Contains(WorkloadIdentity.Realm, response.Headers.WwwAuthenticate.ToString());
    }

    [Fact]
    public async Task AuthorizedWorkload_CanReadThePublicList() =>
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(HttpMethod.Get, "/api/quotes", ProxyToken())).StatusCode);

    [Fact]
    public async Task NoWorkloadToken_Returns401() =>
        AssertWorkloadRejected(HttpStatusCode.Unauthorized, await SendAsync(HttpMethod.Get, "/api/quotes", null));

    [Fact]
    public async Task UserTokenInAuthorization_IsNotAWorkload() =>
        AssertWorkloadRejected(
            HttpStatusCode.Unauthorized,
            await SendAsync(HttpMethod.Get, "/api/quotes", UserToken("alice")));

    [Fact]
    public async Task WorkloadWithoutTheRole_Returns403() =>
        AssertWorkloadRejected(
            HttpStatusCode.Forbidden,
            await SendAsync(HttpMethod.Get, "/api/quotes", ProxyToken(role: "Something.Else")));

    [Fact]
    public async Task UserTokenCarryingTheRole_Returns403() =>
        AssertWorkloadRejected(
            HttpStatusCode.Forbidden,
            await SendAsync(HttpMethod.Get, "/api/quotes", ProxyToken(scp: "access_as_user")));

    [Fact]
    public async Task WrongAudience_UnknownKey_AndExpired_Return401()
    {
        string[] bad =
        [
            ProxyToken(audience: "33333333-3333-3333-3333-333333333333"),
            ProxyToken(key: new RsaSecurityKey(RSA.Create(2048)) { KeyId = "attacker" }),
            ProxyToken(issuedAt: DateTime.UtcNow.AddHours(-1))
        ];

        foreach (var token in bad)
        {
            AssertWorkloadRejected(HttpStatusCode.Unauthorized, await SendAsync(HttpMethod.Get, "/api/quotes", token));
        }
    }

    [Fact]
    public async Task WorkloadAlone_CannotActAsAUser()
    {
        var workload = ProxyToken();
        var quote = new { author = "Ada", text = "Hello" };

        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync(HttpMethod.Post, "/api/quotes", workload, body: quote)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync(HttpMethod.Get, "/api/quotes/1", workload)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync(HttpMethod.Delete, "/api/quotes/1", workload)).StatusCode);

        //Nor by repeating its own token where the user's belongs
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync(HttpMethod.Get, "/api/quotes/1", workload, workload)).StatusCode);
    }

    [Fact]
    public async Task UserRulesStillApply_BehindTheWorkload()
    {
        var workload = ProxyToken();
        var alice = UserToken("alice");
        var bob = _tokens.CreateEntraToken("entra-bob", scp: "quotes.write");
        var readOnly = UserToken("carol", withWriteScope: false);
        var quote = new { author = "Ada", text = "Hello" };

        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(HttpMethod.Post, "/api/quotes", workload, readOnly, quote)).StatusCode);

        var created = await SendAsync(HttpMethod.Post, "/api/quotes", workload, alice, quote);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var url = $"/api/quotes/{(await created.Content.ReadFromJsonAsync<QuoteResponse>())!.Id}";

        Assert.Equal(HttpStatusCode.OK, (await SendAsync(HttpMethod.Get, url, workload, bob)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(HttpMethod.Delete, url, workload, bob)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(HttpMethod.Delete, url, workload, alice)).StatusCode);
    }

    [Fact]
    public async Task Health_NeedsNoToken() =>
        Assert.Equal(HttpStatusCode.OK, (await _client.GetAsync("/health")).StatusCode);
}
