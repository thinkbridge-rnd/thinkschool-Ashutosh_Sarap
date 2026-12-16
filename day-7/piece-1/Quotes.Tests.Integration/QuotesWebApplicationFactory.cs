using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using Quotes.Tests.Integration.Fakes;
using QuotesApi.Auth;
using QuotesApi.Data;
using QuotesApi.Interfaces;

namespace Quotes.Tests.Integration;

//Runs the real QuotesApi (endpoints, repositories, middleware, authentication, authorization,
//startup migrations) with three test replacements: a database on the Testcontainers SQL Server,
//a fixed clock, and test-only JWT settings. Create one per test so every test gets its own database.
public sealed class QuotesWebApplicationFactory : WebApplicationFactory<Program>
{
    public const string InternalIssuer = "quotes-api-integration";
    public const string InternalAudience = "quotes-api-integration";

    //A made-up Entra tenant and app registration; tokens for it are signed with EntraSigningKey
    public const string EntraIssuer = "https://login.microsoftonline.com/11111111-1111-1111-1111-111111111111/v2.0";
    public const string EntraAudience = "22222222-2222-2222-2222-222222222222";

    //A new, uniquely named database on the shared SQL Server container. It does not exist yet:
    //Program.cs creates it when it runs Database.MigrateAsync() at startup.
    private readonly string _connectionString;

    //A fixed, random-per-factory key: no dependency on user secrets or appsettings
    private readonly string _internalKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
    private readonly RsaSecurityKey _entraSigningKey = new(RSA.Create(2048)) { KeyId = "integration-test-key" };

    public QuotesWebApplicationFactory(string sqlServerConnectionString) =>
        _connectionString = new SqlConnectionStringBuilder(sqlServerConnectionString)
        {
            InitialCatalog = $"QuotesApiTest_{Guid.NewGuid():N}"
        }.ConnectionString;

    public FakeClock Clock { get; } = new(new DateTimeOffset(2026, 1, 15, 9, 30, 0, TimeSpan.Zero));

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("Jwt:Key", _internalKey);
        builder.UseSetting("Jwt:Issuer", InternalIssuer);
        builder.UseSetting("Jwt:Audience", InternalAudience);
        builder.UseSetting("AzureAd:Authority", EntraIssuer);
        builder.UseSetting("AzureAd:Audience", EntraAudience);

        builder.ConfigureTestServices(services =>
        {
            //Point the app at this factory's database on the Testcontainers SQL Server instead of the
            //appsettings connection string. Program.cs still runs Database.MigrateAsync() at startup.
            services.RemoveAll<DbContextOptions<AppDbContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
            services.AddDbContext<AppDbContext>(options => options.UseSqlServer(_connectionString));

            services.RemoveAll<IClock>();
            services.AddSingleton<IClock>(Clock);

            //Entra normally downloads the tenant's issuer and public keys from Microsoft.
            //Give it a fixed copy with the test key instead; all validation rules stay the app's own.
            services.Configure<JwtBearerOptions>(AuthSchemes.Entra, options =>
                options.Configuration = new OpenIdConnectConfiguration
                {
                    Issuer = EntraIssuer,
                    SigningKeys = { _entraSigningKey }
                });
        });
    }

    //A self-issued (InternalJwt) access token; pass scope: null for a user without write permission
    public string CreateInternalToken(string userId, string? scope = ScopeAuthorization.QuotesWrite) =>
        CreateToken(
            userId,
            InternalIssuer,
            InternalAudience,
            scope is null ? [] : new() { ["scope"] = scope },
            JwtTokenGenerator.CreateSigningKey(_internalKey),
            SecurityAlgorithms.HmacSha256);

    //An Entra-style (EntraJwt) access token; Entra puts permissions in "scp"
    public string CreateEntraToken(string userId, string scp) =>
        CreateToken(
            userId,
            EntraIssuer,
            EntraAudience,
            new() { ["scp"] = scp },
            _entraSigningKey,
            SecurityAlgorithms.RsaSha256);

    //JwtBearer checks expiry against the real system time (it does not use IClock),
    //so test tokens are valid for 10 minutes from the real "now"
    private static string CreateToken(
        string userId,
        string issuer,
        string audience,
        Dictionary<string, object> claims,
        SecurityKey key,
        string algorithm) =>
        new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = issuer,
            Audience = audience,
            Claims = new Dictionary<string, object>(claims) { ["sub"] = userId },
            Expires = DateTime.UtcNow.AddMinutes(10),
            SigningCredentials = new SigningCredentials(key, algorithm)
        });

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);

        //Drop this test's database so the shared container does not fill up
        if (disposing)
        {
            using var dbContext = new AppDbContext(
                new DbContextOptionsBuilder<AppDbContext>().UseSqlServer(_connectionString).Options);
            dbContext.Database.EnsureDeleted();
        }
    }
}
