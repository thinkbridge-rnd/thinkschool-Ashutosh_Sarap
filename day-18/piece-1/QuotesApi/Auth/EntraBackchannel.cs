using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Http.Resilience;
using Polly;

namespace QuotesApi.Auth;

//The HTTP client the Entra and Workload JwtBearer schemes use to download the tenant's OpenID Connect metadata
//and signing keys. Incoming tokens are still validated locally; only those downloads go over HTTP.
public sealed class EntraBackchannel
{
    public const string ClientName = "entra-backchannel";
}

public static class EntraBackchannelExtensions
{
    public static IServiceCollection AddEntraBackchannel(this IServiceCollection services)
    {
        services.AddHttpClient(EntraBackchannel.ClientName)
            .AddResilienceHandler("default", (pipeline, context) =>
            {
                var logger = context.ServiceProvider.GetRequiredService<ILogger<EntraBackchannel>>();

                //Outermost, so one 10-second budget covers the whole call: every attempt and every wait
                //between retries. No per-attempt timeout, so there is only one timeout to reason about.
                pipeline.AddTimeout(TimeSpan.FromSeconds(10));

                //Default ShouldHandle = transient only: 5xx, 408, 429, HttpRequestException and timeouts.
                //400/401/403/404 are returned at once. Delays ~0.5s, ~1s, ~2s (+ jitter) fit inside 10s.
                pipeline.AddRetry(new HttpRetryStrategyOptions
                {
                    MaxRetryAttempts = 3,
                    BackoffType = DelayBackoffType.Exponential,
                    UseJitter = true,
                    Delay = TimeSpan.FromMilliseconds(500),
                    OnRetry = args =>
                    {
                        //Only the status code or exception type/message: never headers, tokens or bodies
                        var reason = args.Outcome.Result is { } response
                            ? $"HTTP {(int)response.StatusCode} {response.StatusCode}"
                            : $"{args.Outcome.Exception?.GetType().Name}: {args.Outcome.Exception?.Message}";

                        logger.LogWarning(
                            "Entra backchannel retry {RetryAttempt} of {MaxRetryAttempts} in {RetryDelayMs} ms. Reason: {FailureReason}",
                            args.AttemptNumber + 1,
                            3,
                            (int)args.RetryDelay.TotalMilliseconds,
                            reason);

                        return default;
                    }
                });

                //Inside the retry, so every attempt counts. Metadata downloads are rare (Entra caches
                //them for hours), so the default minimum of 100 calls would never be reached. 5 means one
                //exhausted retry cycle (4 attempts) does not trip it on its own, but continued failures do.
                pipeline.AddCircuitBreaker(new HttpCircuitBreakerStrategyOptions
                {
                    FailureRatio = 0.5,
                    SamplingDuration = TimeSpan.FromSeconds(30),
                    MinimumThroughput = 5,
                    BreakDuration = TimeSpan.FromSeconds(30)
                });
            });

        //Only the schemes that validate Entra's tokens get this client; InternalJwt never makes HTTP calls
        foreach (var scheme in new[] { AuthSchemes.Entra, AuthSchemes.Workload })
        {
            services.AddOptions<JwtBearerOptions>(scheme)
                .Configure<IHttpClientFactory>((options, httpClientFactory) =>
                    options.Backchannel = httpClientFactory.CreateClient(EntraBackchannel.ClientName));
        }

        return services;
    }
}
