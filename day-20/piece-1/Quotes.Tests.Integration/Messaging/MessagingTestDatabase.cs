using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Quotes.Tests.Integration.Fakes;
using QuotesApi.Data;
using QuotesApi.Interfaces;
using QuotesApi.Messaging;

namespace Quotes.Tests.Integration.Messaging;

//A migrated throwaway database plus the scoped services a worker resolves from it
public sealed class MessagingTestDatabase : IAsyncDisposable
{
    private readonly string _connectionString;
    private readonly ServiceProvider _services;

    private MessagingTestDatabase(string connectionString, IInterceptor[] interceptors)
    {
        _connectionString = connectionString;
        _services = new ServiceCollection()
            //The same retry setting as the app: it restricts how transactions may be used
            .AddDbContext<AppDbContext>(options =>
                options.UseSqlServer(connectionString, sqlServer => sqlServer.EnableRetryOnFailure())
                    .AddInterceptors(interceptors))
            .AddSingleton<IClock>(new FakeClock(new DateTimeOffset(2026, 1, 15, 9, 30, 0, TimeSpan.Zero)))
            .AddScoped<IMessageDeduplicationService, MessageDeduplicationService>()
            .BuildServiceProvider(validateScopes: true);
    }

    public IServiceScopeFactory ScopeFactory => _services.GetRequiredService<IServiceScopeFactory>();

    //The interceptors let a test make chosen database commands fail
    public static async Task<MessagingTestDatabase> CreateAsync(
        string sqlServerConnectionString, params IInterceptor[] interceptors)
    {
        var connectionString = new SqlConnectionStringBuilder(sqlServerConnectionString)
        {
            InitialCatalog = $"MessagingTest_{Guid.NewGuid():N}"
        }.ConnectionString;
        var database = new MessagingTestDatabase(connectionString, interceptors);
        await database.UseContextAsync(async context =>
        {
            await context.Database.MigrateAsync();
            return true;
        });
        return database;
    }

    //The same, already migrated database with interceptors added
    public MessagingTestDatabase WithInterceptors(params IInterceptor[] interceptors) =>
        new(_connectionString, interceptors);

    public async Task<T> UseContextAsync<T>(Func<AppDbContext, Task<T>> use)
    {
        await using var scope = _services.CreateAsyncScope();
        return await use(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    public Task<int> CountProcessedAsync(Guid messageId) =>
        UseContextAsync(context => context.ProcessedMessages.CountAsync(m => m.MessageId == messageId));

    public async ValueTask DisposeAsync()
    {
        await UseContextAsync(context => context.Database.EnsureDeletedAsync());
        await _services.DisposeAsync();
    }
}
