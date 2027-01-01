using Azure.Core;
using Azure.Identity;
using QuotesBff;
using Yarp.ReverseProxy.Transforms;

var builder = WebApplication.CreateBuilder(args);

var apiScope = builder.Configuration["QuotesApi:Scope"]
    ?? throw new InvalidOperationException("QuotesApi:Scope is missing");
var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];

//The system-assigned Managed Identity and nothing else. DefaultAzureCredential would also try a client
//secret from environment variables; this credential fails instead of falling back to one.
builder.Services.AddSingleton<TokenCredential>(
    new ManagedIdentityCredential(ManagedIdentityId.SystemAssigned));

builder.Services.AddProblemDetails();
builder.Services.AddHealthChecks();

//The browser only ever calls this proxy, so this is the only CORS policy in the system.
//No AllowCredentials: the user's token travels in a header, never in a cookie.
builder.Services.AddCors(options => options.AddDefaultPolicy(policy => policy
    .WithOrigins(allowedOrigins)
    .WithMethods("GET", "POST", "DELETE")
    .WithHeaders("Authorization", "Content-Type")
    .SetPreflightMaxAge(TimeSpan.FromHours(1))));

//The routes in appsettings.json are the whole surface: any other API path is a 404 here
builder.Services.AddReverseProxy()
    .LoadFromConfig(builder.Configuration.GetSection("ReverseProxy"))
    .AddTransforms(context =>
    {
        context.AddRequestTransform(WorkloadToken.ApplyAsync);
        context.AddResponseTransform(WorkloadToken.HideRejectionAsync);
    });

var app = builder.Build();

app.UseExceptionHandler();
app.UseCors();
app.MapHealthChecks("/health");
app.MapReverseProxy(proxy => proxy.Use((context, next) => WorkloadToken.AcquireAsync(context, next, apiScope)));
app.Run();

//Makes the entry point visible to QuotesBff.Tests
public partial class Program;
