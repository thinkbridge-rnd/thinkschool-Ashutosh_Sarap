
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using System.IdentityModel.Tokens.Jwt;
using QuotesApi.Auth;
using QuotesApi.Data;
using QuotesApi.Endpoints;
using QuotesApi.Extensions;
using QuotesApi.InterfaceImplementation;
using QuotesApi.Interfaces;

var builder = WebApplication.CreateBuilder(args);

string secretKey = builder.Configuration["Jwt:Key"]
    ?? throw new InvalidOperationException("JWT key is missing");

string authority = builder.Configuration["AzureAd:Authority"]
    ?? throw new InvalidOperationException("AzureAd Authority is missing");

string audience = builder.Configuration["AzureAd:Audience"]
    ?? throw new InvalidOperationException("AzureAd Audience is missing");

const string InternalJwtScheme = "InternalJwt";
const string EntraJwtScheme = "EntraJwt";
const string SmartJwtScheme = "SmartJwt";

// Services
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddValidation();

builder.Services.AddSingleton<IClock, QuotesApi.InterfaceImplementation.SystemClock>();
builder.Services.AddTransient<IIdGenerator, GuidIdGenerator>();
builder.Services.AddSingleton<JwtTokenGenerator>();
builder.Services.AddScoped<RefreshTokenService>();

// Authentication
builder.Services
    .AddAuthentication(options =>
    {
        options.DefaultAuthenticateScheme = SmartJwtScheme;
        options.DefaultChallengeScheme = SmartJwtScheme;
    })
    .AddPolicyScheme(SmartJwtScheme, SmartJwtScheme, options =>
    {
        options.ForwardDefaultSelector = context =>
        {
            var authorization = context.Request.Headers.Authorization
                .FirstOrDefault();

            if (authorization?.StartsWith(
                "Bearer ", StringComparison.OrdinalIgnoreCase) != true)
            {
                return InternalJwtScheme;
            }

            var token = authorization["Bearer ".Length..].Trim();

            try
            {
                var jwt = new JwtSecurityTokenHandler()
                    .ReadJwtToken(token);

                return jwt.Issuer.StartsWith(
                    "https://login.microsoftonline.com/",
                    StringComparison.OrdinalIgnoreCase)
                    ? EntraJwtScheme
                    : InternalJwtScheme;
            }
            catch
            {
                return InternalJwtScheme;
            }
        };
    })
    .AddJwtBearer(InternalJwtScheme, options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = JwtTokenGenerator.CreateSigningKey(secretKey),
            ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
            RequireSignedTokens = true,
            ValidateLifetime = true,
            RequireExpirationTime = true,
            ClockSkew = TimeSpan.Zero,
            ValidateIssuer = false,
            ValidateAudience = false
        };
    })
    .AddJwtBearer(EntraJwtScheme, options =>
    {
        options.Authority = authority;
        options.Audience = audience;

        // Preserve original JWT claim names, including "scp".
        options.MapInboundClaims = false;

        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true
        };
    });

// Authorization
builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("InternalUser", policy =>
    {
        policy.AddAuthenticationSchemes(InternalJwtScheme);
        policy.RequireAuthenticatedUser();
    });

    options.AddPolicy("EntraUser", policy =>
    {
        policy.AddAuthenticationSchemes(EntraJwtScheme);
        policy.RequireAuthenticatedUser();
        policy.RequireClaim("scp", "access_as_user");
    });

    //Claim-based policy: the token must carry scope=quotes.write
    options.AddPolicy("can-edit-quotes", policy =>
    {
        policy.RequireAuthenticatedUser();
        policy.RequireClaim("scope", "quotes.write");
    });

    //Custom requirement: only the quote's owner may delete it
    options.AddPolicy("can-delete-own-quote", policy =>
    {
        policy.RequireAuthenticatedUser();
        policy.AddRequirements(new QuoteOwnerRequirement());
    });
});

//Scoped because the handler uses IQuoteRepository, which depends on the scoped DbContext
builder.Services.AddScoped<IAuthorizationHandler, QuoteOwnerHandler>();

var app = builder.Build();

// Middleware
app.UseExceptionHandler();
app.UseAuthentication();
app.UseAuthorization();

// Database migration
await using (var scope = app.Services.CreateAsyncScope())
{
    var dbContext = scope.ServiceProvider
        .GetRequiredService<AppDbContext>();

    await dbContext.Database.MigrateAsync(
        app.Lifetime.ApplicationStopping);
}

// Endpoints
app.MapAuthEndpoints();
app.MapQuoteEndpoints();
app.MapCollectionEndpoints();

app.Run();
