
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using System.IdentityModel.Tokens.Jwt;
using QuotesApi.Auth;
using QuotesApi.BackgroundJobs;
using QuotesApi.Data;
using QuotesApi.Endpoints;
using QuotesApi.Extensions;
using QuotesApi.InterfaceImplementation;
using QuotesApi.Interfaces;
using QuotesApi.QuotesCommandQueries.Commands;
using Serilog;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Azure.Identity;
using Azure.Monitor.OpenTelemetry.AspNetCore;

var builder = WebApplication.CreateBuilder(args);


// Connect application configuration to Azure Key Vault
// var keyVaultUri = builder.Configuration["KeyVault:VaultUri"]
//     ?? throw new InvalidOperationException("Key Vault URI is missing");

// builder.Configuration.AddAzureKeyVault(
//     new Uri(keyVaultUri),
//     new DefaultAzureCredential());

// // Retrieve Application Insights connection string from Key Vault this is for local development
// // var appInsightsConnectionString =
// //     builder.Configuration["AppInsightsConnectionString"]
// //     ?? throw new InvalidOperationException(
// //         "Application Insights connection string is missing");

// var appInsightsConnectionString =
//     builder.Configuration["APPLICATIONINSIGHTS_CONNECTION_STRING"]
//     ?? throw new InvalidOperationException(
//         "Application Insights connection string is missing");

// Integration tests run as "Testing" and must not depend on Azure
var isTesting = builder.Environment.IsEnvironment("Testing");

// Local development runs fully local (LocalDB, no Key Vault, no Application Insights).
// Key Vault is added last, so loading it here would override the local connection string.
var useAzure = !isTesting && !builder.Environment.IsDevelopment();

// Connect application configuration to Azure Key Vault
if (useAzure)
{
    var keyVaultUri = builder.Configuration["KeyVault:VaultUri"]
        ?? throw new InvalidOperationException("Key Vault URI is missing");

    builder.Configuration.AddAzureKeyVault(
        new Uri(keyVaultUri),
        new DefaultAzureCredential());
}


//Sinks (Console) and log levels come from the "Serilog" section of appsettings.json
builder.Host.UseSerilog((context, configuration) =>
{
    configuration.ReadFrom.Configuration(context.Configuration)
        .Enrich.FromLogContext();
});

//One "Jwt" section feeds both JwtTokenGenerator (via IOptions<JwtOptions>) and the InternalJwt validation below
var jwtSection = builder.Configuration.GetSection(JwtOptions.SectionName);
builder.Services.Configure<JwtOptions>(jwtSection);
var jwtOptions = jwtSection.Get<JwtOptions>() ?? new JwtOptions();

string secretKey = jwtOptions.Key
    ?? throw new InvalidOperationException("JWT key is missing");

string internalIssuer = jwtOptions.Issuer
    ?? throw new InvalidOperationException("JWT issuer is missing");

string internalAudience = jwtOptions.Audience
    ?? throw new InvalidOperationException("JWT audience is missing");

string authority = builder.Configuration["AzureAd:Authority"]
    ?? throw new InvalidOperationException("AzureAd Authority is missing");

string audience = builder.Configuration["AzureAd:Audience"]
    ?? throw new InvalidOperationException("AzureAd Audience is missing");

//In Azure only quotes-bff may call the API. Defaults to required there, so a missing setting fails closed.
var workloadRequired = builder.Configuration.GetValue<bool?>(WorkloadIdentity.RequiredSetting) ?? useAzure;

//Both user schemes read the user's token from the same place. NoResult stops JwtBearer from falling
//back to "Authorization", which holds the workload's token when the workload is required.
Task ReadUserToken(MessageReceivedContext context)
{
    context.Token = WorkloadIdentity.GetUserToken(context.Request, workloadRequired);
    if (context.Token is null)
    {
        context.NoResult();
    }

    return Task.CompletedTask;
}

// Services
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddValidation();

//Finds every IRequestHandler in this assembly (CreateQuoteHandler, GetQuotesHandler) and registers ISender/IMediator
builder.Services.AddMediatR(cfg => cfg.RegisterServicesFromAssemblyContaining<CreateQuoteCommand>());

builder.Services.AddSingleton<IClock, QuotesApi.InterfaceImplementation.SystemClock>();
builder.Services.AddTransient<IIdGenerator, GuidIdGenerator>();
builder.Services.AddSingleton<JwtTokenGenerator>();
builder.Services.AddScoped<RefreshTokenService>();

//Singleton: the endpoint and the worker must share one queue. 100 waiting jobs is an assumed limit;
//at 10 seconds a job that is already about 17 minutes of backlog.
builder.Services.AddSingleton<IQuoteJobQueue>(new QuoteJobQueue(capacity: 100));
builder.Services.AddHostedService<QuoteJobWorker>();

//Polly retry, circuit breaker and timeout around Entra's metadata/signing-key downloads
builder.Services.AddEntraBackchannel();

// Authentication
builder.Services
    .AddAuthentication(options =>
    {
        options.DefaultAuthenticateScheme = AuthSchemes.Smart;
        options.DefaultChallengeScheme = AuthSchemes.Smart;
    })
    //Only picks which validator runs, using the token's (not yet trusted) issuer.
    //Both targets fully validate the token, so a forged issuer just fails validation there.
    .AddPolicyScheme(AuthSchemes.Smart, AuthSchemes.Smart, options =>
    {
        options.ForwardDefaultSelector = context =>
        {
            var token = WorkloadIdentity.GetUserToken(context.Request, workloadRequired);

            if (token is null)
            {
                return AuthSchemes.Internal;
            }

            try
            {
                var jwt = new JwtSecurityTokenHandler()
                    .ReadJwtToken(token);

                return jwt.Issuer?.StartsWith(
                    "https://login.microsoftonline.com/",
                    StringComparison.OrdinalIgnoreCase) == true
                    ? AuthSchemes.Entra
                    : AuthSchemes.Internal;
            }
            catch
            {
                return AuthSchemes.Internal;
            }
        };
    })
    .AddJwtBearer(AuthSchemes.Internal, options =>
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
            ValidateIssuer = true,
            ValidIssuer = internalIssuer,
            ValidateAudience = true,
            ValidAudience = internalAudience,
            //Lets authorization tell which scheme produced an identity (see ScopeAuthorization)
            AuthenticationType = AuthSchemes.Internal
        };
        options.Events = new JwtBearerEvents { OnMessageReceived = ReadUserToken };
    })
    .AddJwtBearer(AuthSchemes.Entra, options =>
    {
        //Issuer and signing keys come from the tenant's OpenID Connect metadata
        options.Authority = authority;
        options.Audience = audience;

        // Preserve original JWT claim names, including "scp".
        options.MapInboundClaims = false;

        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            RequireExpirationTime = true,
            ValidateIssuerSigningKey = true,
            RequireSignedTokens = true,
            ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
            AuthenticationType = AuthSchemes.Entra
        };

        options.Events = new JwtBearerEvents
        {
            OnMessageReceived = ReadUserToken,

            //The SPA and this API share an app registration, so an ID token issued to the SPA
            //has this API as its audience too. Only a user's access token carries "scp": a
            //workload's token has "roles" instead, and a workload must never pass as a user.
            OnTokenValidated = context =>
            {
                if (context.Principal?.HasClaim(c => c.Type == "scp") != true)
                {
                    context.Fail("Token is not a user access token (no scp claim).");
                }

                return Task.CompletedTask;
            }
        };
    })
    //The Managed Identity token of the calling workload, always read from "Authorization".
    //Who may call is decided in UseRequiredWorkloadIdentity.
    .AddJwtBearer(AuthSchemes.Workload, options =>
    {
        options.Authority = authority;
        options.Audience = audience;
        options.MapInboundClaims = false;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            RequireExpirationTime = true,
            ValidateIssuerSigningKey = true,
            RequireSignedTokens = true,
            ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
            AuthenticationType = AuthSchemes.Workload
        };
    });

// Authorization
builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("InternalUser", policy =>
    {
        policy.AddAuthenticationSchemes(AuthSchemes.Internal);
        policy.RequireAuthenticatedUser();
    });

    options.AddPolicy("EntraUser", policy =>
    {
        policy.AddAuthenticationSchemes(AuthSchemes.Entra);
        policy.RequireAuthenticatedUser();
        policy.RequireScope("access_as_user");
    });

    //Write permission: "scope" in our own tokens, "scp" in Entra tokens (see ScopeAuthorization)
    options.AddPolicy("can-edit-quotes", policy =>
    {
        policy.RequireAuthenticatedUser();
        policy.RequireScope(ScopeAuthorization.QuotesWrite);
    });

    //Write permission, and the caller must own the quote
    options.AddPolicy("can-delete-own-quote", policy =>
    {
        policy.RequireAuthenticatedUser();
        policy.RequireScope(ScopeAuthorization.QuotesWrite);
        policy.AddRequirements(new QuoteOwnerRequirement());
    });

    //Write permission, and the caller must own the collection
    options.AddPolicy("can-edit-own-collection", policy =>
    {
        policy.RequireAuthenticatedUser();
        policy.RequireScope(ScopeAuthorization.QuotesWrite);
        policy.AddRequirements(new CollectionOwnerRequirement());
    });
});

//Scoped because the handlers use repositories, which depend on the scoped DbContext
builder.Services.AddScoped<IAuthorizationHandler, QuoteOwnerHandler>();
builder.Services.AddScoped<IAuthorizationHandler, CollectionOwnerHandler>();


// builder.Services.AddOpenTelemetry()
//     .ConfigureResource(resource => resource
//         .AddService("QuotesApi"))
//     .WithTracing(tracing => tracing
//         .AddEntityFrameworkCoreInstrumentation()
//         .AddSource("QuotesApi")
//         .AddOtlpExporter())
//     .UseAzureMonitor(options =>
//     {
//         options.ConnectionString = appInsightsConnectionString;
//     });

var telemetry = builder.Services.AddOpenTelemetry()
    .ConfigureResource(resource => resource
        .AddService("QuotesApi"))
    .WithTracing(tracing => tracing
        .AddEntityFrameworkCoreInstrumentation()
        .AddSource("QuotesApi")
        .AddOtlpExporter());

if (useAzure)
{
    var appInsightsConnectionString =
        builder.Configuration["APPLICATIONINSIGHTS_CONNECTION_STRING"]
        ?? throw new InvalidOperationException(
            "Application Insights connection string is missing");

    telemetry.UseAzureMonitor(options =>
    {
        options.ConnectionString = appInsightsConnectionString;
    });
}

// Health checks
builder.Services.AddHealthChecks();

var app = builder.Build();

//Serilog: TraceId = the OpenTelemetry trace id, so a log line can be looked up in Aspire.
//Falls back to ASP.NET Core's request id if no Activity was started for this request.
app.Use(async (context, next) =>
{
    var traceId = System.Diagnostics.Activity.Current?.TraceId.ToString()
        ?? context.TraceIdentifier;

    using (Serilog.Context.LogContext.PushProperty("TraceId", traceId))
    {
        await next();
    }
});

// Middleware
app.UseExceptionHandler();
if (workloadRequired)
{
    app.UseRequiredWorkloadIdentity();
}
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
app.MapHealthChecks("/health");
//N+1 demo endpoints: anonymous and slow on purpose, so never outside a developer's machine
if (app.Environment.IsDevelopment())
{
    app.MapPerformanceEndpoints();
}
app.Run();
