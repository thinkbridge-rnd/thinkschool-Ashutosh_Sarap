using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.StackExchangeRedis;
using QuotesApi.Data;
using QuotesApi.Diagnostics;
using QuotesApi.Exceptions;
using QuotesApi.Repositories;

namespace QuotesApi.Extensions;

public static class InfrastructureExtensions
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddDbContext<AppDbContext>(options =>
            options.UseSqlServer(
                WithResumeTimeout(configuration.GetConnectionString("DefaultConnection")),
                sqlServer => sqlServer.EnableRetryOnFailure())
            .AddInterceptors(SqlCommandCounter.Instance));

        //L2 of HybridCache. Without a connection string HybridCache still works, with its in-memory L1 only.
        var redisConnectionString = configuration.GetConnectionString("Redis");
        if (!string.IsNullOrWhiteSpace(redisConnectionString))
        {
            services.AddStackExchangeRedisCache(options =>
            {
                options.Configuration = redisConnectionString;
                options.InstanceName = "quotes-api:";
            });

            //Replaces the plain Redis cache registered above, so HybridCache goes through Polly
            services.AddSingleton<RedisCache>();
            services.AddSingleton<IDistributedCache>(provider => new ResilientRedisCache(
                provider.GetRequiredService<RedisCache>(),
                provider.GetRequiredService<ILogger<ResilientRedisCache>>()));
        }

        services.AddHybridCache();

        services.AddScoped<IQuoteRepository, QuoteRepository>();
        services.AddScoped<ICollectionRepository, CollectionRepository>();
        services.AddExceptionHandler<DomainExceptionHandler>();
        services.AddExceptionHandler<GlobalExceptionHandler>();
        services.AddProblemDetails();

        return services;
    }

    //The Azure SQL database is serverless and pauses when idle. Resuming took longer than the default
    //connect timeout, so the first request after a pause failed with a 500.
    private static string? WithResumeTimeout(string? connectionString)
    {
        const int resumeSeconds = 60;
        if (string.IsNullOrEmpty(connectionString))
        {
            return connectionString;
        }

        var builder = new SqlConnectionStringBuilder(connectionString);
        builder.ConnectTimeout = Math.Max(builder.ConnectTimeout, resumeSeconds);
        return builder.ConnectionString;
    }
}
