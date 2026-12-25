using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using QuotesApi.Auth;
using QuotesApi.Data;
using QuotesApi.Models;
using QuotesApi.Tests.Fakes;

namespace QuotesApi.Tests.Api;

//Runs the real app, with its real authentication and authorization pipeline, against its own
//throwaway database on the shared Testcontainers SQL Server. Every request opens its own pooled
//connection, as in production, so concurrent requests really run in parallel on the real provider.
public sealed class QuotesApiFactory(SqlServerContainerFixture sqlServer) : WebApplicationFactory<Program>
{
    public const string InternalIssuer = "quotes-api-test";
    public const string InternalAudience = "quotes-api-test";

    //A made-up tenant and app registration. Tokens for them are signed with EntraSigningKey,
    //which only the tests know, so no real Microsoft login or tenant secret is needed.
    public const string EntraTenantId = "11111111-1111-1111-1111-111111111111";
    public const string EntraIssuer = $"https://login.microsoftonline.com/{EntraTenantId}/v2.0";
    public const string EntraAudience = "22222222-2222-2222-2222-222222222222";

    //Created by Program.cs (Database.MigrateAsync) at startup, dropped in Dispose
    private readonly string _connectionString = new SqlConnectionStringBuilder(sqlServer.ConnectionString)
    {
        InitialCatalog = $"QuotesApiTest_{Guid.NewGuid():N}"
    }.ConnectionString;
    private readonly CollectionWriteCancellationInterceptor _writeInterceptor = new();

    public RsaSecurityKey EntraSigningKey { get; } = new(RSA.Create(2048)) { KeyId = "test-entra-key" };

    internal CollectionWriteCancellationInterceptor WriteInterceptor => _writeInterceptor;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");

        //A fresh random key per test run, so tests never depend on the developer's user secrets
        builder.UseSetting(
            "Jwt:Key",
            Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));
        builder.UseSetting("Jwt:Issuer", InternalIssuer);
        builder.UseSetting("Jwt:Audience", InternalAudience);
        builder.UseSetting("AzureAd:Authority", EntraIssuer);
        builder.UseSetting("AzureAd:Audience", EntraAudience);

        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<DbContextOptions<AppDbContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
            services.AddDbContext<AppDbContext>(options =>
                options
                    .UseSqlServer(_connectionString)
                    .AddInterceptors(_writeInterceptor));

            //The only Entra test seam: instead of downloading the tenant's OpenID metadata
            //(issuer + public keys) from Microsoft, the scheme gets a fixed copy with the test
            //key. Signature, issuer, audience, lifetime, algorithm and the access-token check
            //are still done by the app's own EntraJwt configuration.
            foreach (var scheme in new[] { AuthSchemes.Entra, AuthSchemes.Workload })
            {
                services.Configure<JwtBearerOptions>(scheme, options =>
                    options.Configuration = new OpenIdConnectConfiguration
                    {
                        Issuer = EntraIssuer,
                        SigningKeys = { EntraSigningKey }
                    });
            }
        });
    }

    //Signs a token with the app's real generator; pass a past time to get an already-expired token
    public string CreateAccessToken(DateTimeOffset? issuedAt = null)
    {
        var generator = new JwtTokenGenerator(
            Services.GetRequiredService<IOptions<JwtOptions>>(),
            new FakeClock(issuedAt ?? DateTimeOffset.UtcNow));

        return generator.CreateAccessToken(
            new User { Id = 1, Email = "test@example.com", PasswordHash = "unused" });
    }

    //An internal token for any user id, with or without the quotes.write scope
    public string CreateAccessToken(string userId, bool withWriteScope) =>
        CreateInternalToken(
            userId,
            withWriteScope ? new() { ["scope"] = ScopeAuthorization.QuotesWrite } : null);

    //An internal (HS256) token; every part can be overridden to build a deliberately bad token
    public string CreateInternalToken(
        string userId,
        Dictionary<string, object>? claims = null,
        string issuer = InternalIssuer,
        string audience = InternalAudience,
        SecurityKey? key = null) =>
        Sign(
            userId,
            claims,
            issuer,
            audience,
            key ?? JwtTokenGenerator.CreateSigningKey(
                Services.GetRequiredService<IConfiguration>()["Jwt:Key"]!),
            DateTime.UtcNow);

    //An Entra-style (RS256) token. scp = null and no "roles" makes it look like an ID token.
    public string CreateEntraToken(
        string userId,
        string? scp,
        Dictionary<string, object>? claims = null,
        string issuer = EntraIssuer,
        string audience = EntraAudience,
        SecurityKey? key = null,
        DateTime? issuedAt = null)
    {
        claims = new Dictionary<string, object>(claims ?? []) { ["ver"] = "2.0", ["tid"] = EntraTenantId };
        if (scp is not null)
        {
            claims["scp"] = scp;
        }

        return Sign(userId, claims, issuer, audience, key ?? EntraSigningKey, issuedAt ?? DateTime.UtcNow);
    }

    private static string Sign(
        string userId,
        Dictionary<string, object>? claims,
        string issuer,
        string audience,
        SecurityKey key,
        DateTime issuedAt)
    {
        var algorithm = key is SymmetricSecurityKey
            ? SecurityAlgorithms.HmacSha256
            : SecurityAlgorithms.RsaSha256;

        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = issuer,
            Audience = audience,
            Claims = new Dictionary<string, object>(claims ?? []) { [JwtRegisteredClaimNames.Sub] = userId },
            IssuedAt = issuedAt,
            NotBefore = issuedAt,
            Expires = issuedAt.AddMinutes(10),
            SigningCredentials = new SigningCredentials(key, algorithm)
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);

        //Drop this factory's database so the shared container does not fill up
        if (disposing)
        {
            using var dbContext = new AppDbContext(
                new DbContextOptionsBuilder<AppDbContext>().UseSqlServer(_connectionString).Options);
            dbContext.Database.EnsureDeleted();
        }
    }
}
