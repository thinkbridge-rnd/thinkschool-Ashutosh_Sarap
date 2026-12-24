using System.Net;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using QuotesApi.Auth;
using QuotesApi.Tests.Fakes;
using Xunit.Abstractions;

namespace QuotesApi.Tests.Auth;

//Exercises the real "entra-backchannel" client and its resilience handler (AddEntraBackchannel, as
//Program.cs registers it). Only the network is faked: a handler answers in memory, so no request
//reaches Microsoft Entra ID, Azure or any other real server.
public sealed class EntraBackchannelTests(ITestOutputHelper output)
{
    private const string Authority = "https://login.microsoftonline.com/11111111-1111-1111-1111-111111111111/v2.0";
    private const string MetadataUrl = Authority + "/.well-known/openid-configuration";
    private const string JwksUrl = "https://login.microsoftonline.com/11111111-1111-1111-1111-111111111111/discovery/v2.0/keys";

    private readonly ListLogger<EntraBackchannel> _logger = new();

    [Fact]
    public async Task Metadata_download_is_retried_after_two_503s_and_then_succeeds()
    {
        var network = new FakeEntraHandler(
            metadataStatuses: [HttpStatusCode.ServiceUnavailable, HttpStatusCode.ServiceUnavailable, HttpStatusCode.OK]);
        using var provider = BuildServices(network);

        //The same ConfigurationManager the Entra scheme uses to fetch metadata before validating a token
        var options = provider.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>().Get(AuthSchemes.Entra);
        var configuration = await options.ConfigurationManager!.GetConfigurationAsync(CancellationToken.None);

        //The third metadata attempt succeeded, and the keys document was then downloaded once
        Assert.Equal(Authority, configuration.Issuer);
        Assert.Equal(3, network.MetadataCalls);
        Assert.Equal(1, network.JwksCalls);

        //One warning per retry: the two 503s were retried, nothing else
        var retries = _logger.Entries.Where(e => e.Message.StartsWith("Entra backchannel retry")).ToList();
        retries.ForEach(e => output.WriteLine($"[{e.Level}] {e.Message}"));
        Assert.Equal(2, retries.Count);
        Assert.All(retries, e => Assert.Equal(LogLevel.Warning, e.Level));
        Assert.Contains("retry 1 of 3", retries[0].Message);
        Assert.Contains("retry 2 of 3", retries[1].Message);
        Assert.All(retries, e => Assert.Contains("HTTP 503 ServiceUnavailable", e.Message));
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task Permanent_failures_are_not_retried(HttpStatusCode status)
    {
        var network = new FakeEntraHandler(metadataStatuses: [status]);
        using var provider = BuildServices(network);

        var backchannel = provider.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>()
            .Get(AuthSchemes.Entra).Backchannel!;
        using var response = await backchannel.GetAsync(MetadataUrl);

        Assert.Equal(status, response.StatusCode);
        Assert.Equal(1, network.MetadataCalls);
        Assert.Empty(_logger.Entries);
    }

    private ServiceProvider BuildServices(FakeEntraHandler network)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        services.AddLogging();
        services.AddSingleton<ILogger<EntraBackchannel>>(_logger);

        //The production registration under test
        services.AddEntraBackchannel();

        //Swap only the bottom of the pipeline (the socket) for the fake; the resilience handler stays
        services.AddHttpClient(EntraBackchannel.ClientName)
            .ConfigurePrimaryHttpMessageHandler(() => network);

        //An Entra scheme with an Authority and no preloaded Configuration, so it has to download metadata
        services.AddAuthentication().AddJwtBearer(AuthSchemes.Entra, options => options.Authority = Authority);

        return services.BuildServiceProvider();
    }

    //Stands in for Entra's metadata endpoint: answers the metadata URL with the given statuses in turn,
    //and the keys URL with an empty key set
    private sealed class FakeEntraHandler(HttpStatusCode[] metadataStatuses) : HttpMessageHandler
    {
        public int MetadataCalls { get; private set; }
        public int JwksCalls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = request.RequestUri!.AbsoluteUri;

            if (url == MetadataUrl)
            {
                var status = metadataStatuses[Math.Min(MetadataCalls, metadataStatuses.Length - 1)];
                MetadataCalls++;

                return Task.FromResult(status == HttpStatusCode.OK
                    ? Json($$"""{"issuer":"{{Authority}}","jwks_uri":"{{JwksUrl}}"}""")
                    : new HttpResponseMessage(status));
            }

            if (url == JwksUrl)
            {
                JwksCalls++;
                return Task.FromResult(Json("""{"keys":[]}"""));
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        private static HttpResponseMessage Json(string body) =>
            new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    }
}
