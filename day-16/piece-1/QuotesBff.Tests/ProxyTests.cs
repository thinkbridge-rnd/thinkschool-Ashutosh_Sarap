using System.Net;
using System.Net.Http.Json;
using Azure.Core;
using Azure.Identity;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace QuotesBff.Tests;

//The real proxy in front of a stand-in API on a local port that records what it receives.
//Only the Managed Identity credential is replaced: it exists nowhere but in Azure.
public sealed class ProxyTests : IAsyncLifetime
{
    private const string SpaOrigin = "https://spa.example.test";

    private readonly WebApplication _api;
    private readonly List<(string Method, string Path, IHeaderDictionary Headers)> _received = [];
    private Action<HttpResponse> _respond = _ => { };
    private WebApplicationFactory<Program> _factory = null!;

    public ProxyTests()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        _api = builder.Build();
        _api.Run(async context =>
        {
            _received.Add((
                context.Request.Method,
                context.Request.Path + context.Request.QueryString,
                new HeaderDictionary(context.Request.Headers.ToDictionary())));
            _respond(context.Response);
            await context.Response.CompleteAsync();
        });
    }

    public async Task InitializeAsync()
    {
        await _api.StartAsync();
        _factory = CreateFactory(new FakeCredential());
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _api.DisposeAsync();
    }

    private WebApplicationFactory<Program> CreateFactory(TokenCredential credential)
    {
        var address = _api.Services.GetRequiredService<IServer>()
            .Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        return new WebApplicationFactory<Program>().WithWebHostBuilder(web =>
        {
            web.UseEnvironment("Production");
            web.UseSetting("Cors:AllowedOrigins:0", SpaOrigin);
            web.UseSetting("ReverseProxy:Clusters:quotes-api:Destinations:primary:Address", address);
            web.ConfigureTestServices(services =>
            {
                services.RemoveAll<TokenCredential>();
                services.AddSingleton(credential);
            });
        });
    }

    [Fact]
    public async Task UserToken_MovesToItsOwnHeader_AndWorkloadTokenTakesAuthorization()
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/quotes/7");
        request.Headers.Add("Authorization", "Bearer user-token");

        await _factory.CreateClient().SendAsync(request);

        var headers = Assert.Single(_received).Headers;
        Assert.Equal("Bearer workload-token", headers.Authorization);
        Assert.Equal("Bearer user-token", headers["X-User-Authorization"]);
    }

    [Fact]
    public async Task AnonymousRequest_CarriesNoUserToken_EvenIfTheCallerForgesTheHeader()
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/quotes?page=1&size=10");
        request.Headers.Add("X-User-Authorization", "Bearer forged");
        request.Headers.Add("Cookie", "a=b");

        await _factory.CreateClient().SendAsync(request);

        var received = Assert.Single(_received);
        Assert.Equal("/api/quotes?page=1&size=10", received.Path);
        Assert.False(received.Headers.ContainsKey("X-User-Authorization"));
        Assert.False(received.Headers.ContainsKey("Cookie"));
    }

    [Theory]
    [InlineData("GET", "/api/collections/1", HttpStatusCode.NotFound)]
    [InlineData("GET", "/api/performance/slow-authors", HttpStatusCode.NotFound)]
    [InlineData("GET", "/api/quotes/abc", HttpStatusCode.NotFound)]
    [InlineData("PUT", "/api/quotes/1", HttpStatusCode.MethodNotAllowed)]
    public async Task UnlistedRoutes_NeverReachTheApi(string method, string path, HttpStatusCode expected)
    {
        var response = await _factory.CreateClient().SendAsync(new HttpRequestMessage(new(method), path));

        Assert.Equal(expected, response.StatusCode);
        Assert.Empty(_received);
    }

    [Fact]
    public async Task UserRejectedByTheApi_StaysA401()
    {
        _respond = response =>
        {
            response.StatusCode = 401;
            response.Headers.WWWAuthenticate = "Bearer";
        };

        var response = await _factory.CreateClient().DeleteAsync("/api/quotes/1");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData(401)]
    [InlineData(403)]
    public async Task ProxyRejectedByTheApi_BecomesA502_SoTheUserStaysLoggedIn(int status)
    {
        _respond = response =>
        {
            response.StatusCode = status;
            response.Headers.WWWAuthenticate = "Bearer realm=\"quotes-workload\"";
        };

        var response = await _factory.CreateClient().GetAsync("/api/quotes");

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        Assert.Empty(response.Headers.WwwAuthenticate);
    }

    [Fact]
    public async Task NoManagedIdentityToken_Returns503_AndDoesNotCallTheApi()
    {
        await using var factory = CreateFactory(new FailingCredential());

        var response = await factory.CreateClient().GetAsync("/api/quotes");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Empty(_received);
    }

    [Theory]
    [InlineData(SpaOrigin, true)]
    [InlineData("https://evil.example.test", false)]
    [InlineData("http://localhost:4200", false)]
    public async Task Preflight_AllowsOnlyTheConfiguredOrigin(string origin, bool allowed)
    {
        var request = new HttpRequestMessage(HttpMethod.Options, "/api/quotes/1");
        request.Headers.Add("Origin", origin);
        request.Headers.Add("Access-Control-Request-Method", "DELETE");
        request.Headers.Add("Access-Control-Request-Headers", "authorization");

        var response = await _factory.CreateClient().SendAsync(request);

        Assert.Equal(allowed, response.Headers.TryGetValues("Access-Control-Allow-Origin", out var values)
            && values.Single() == origin);
        Assert.False(response.Headers.Contains("Access-Control-Allow-Credentials"));
        Assert.Empty(_received);
    }

    [Fact]
    public async Task ErrorResponses_AlsoCarryCors_SoTheBrowserCanReadThem()
    {
        _respond = response => response.StatusCode = 500;
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/quotes") { Content = JsonContent.Create(new { }) };
        request.Headers.Add("Origin", SpaOrigin);

        var response = await _factory.CreateClient().SendAsync(request);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal(SpaOrigin, response.Headers.GetValues("Access-Control-Allow-Origin").Single());
    }

    private sealed class FakeCredential : TokenCredential
    {
        public override AccessToken GetToken(TokenRequestContext context, CancellationToken cancellationToken) =>
            new("workload-token", DateTimeOffset.UtcNow.AddHours(1));

        public override ValueTask<AccessToken> GetTokenAsync(TokenRequestContext context, CancellationToken cancellationToken) =>
            ValueTask.FromResult(GetToken(context, cancellationToken));
    }

    private sealed class FailingCredential : TokenCredential
    {
        public override AccessToken GetToken(TokenRequestContext context, CancellationToken cancellationToken) =>
            throw new CredentialUnavailableException("no managed identity here");

        public override ValueTask<AccessToken> GetTokenAsync(TokenRequestContext context, CancellationToken cancellationToken) =>
            throw new CredentialUnavailableException("no managed identity here");
    }
}
