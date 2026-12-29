using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using QuotesApi.Data;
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
                sqlServer => sqlServer.EnableRetryOnFailure()));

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
