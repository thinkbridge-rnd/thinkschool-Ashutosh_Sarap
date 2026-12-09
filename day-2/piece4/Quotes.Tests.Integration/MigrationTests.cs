using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using QuotesApi.Data;

namespace Quotes.Tests.Integration;

public class MigrationTests
{
    [Fact]
    public async Task Startup_AppliesAllMigrations_AndCreatesApplicationTables()
    {
        //Accessing Services starts the app, and Program.cs runs Database.MigrateAsync() at startup
        using var factory = new QuotesWebApplicationFactory();
        using var scope = factory.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<AppDbContext>().Database;

        var knownMigrations = database.GetMigrations().ToList();
        var appliedMigrations = (await database.GetAppliedMigrationsAsync()).ToList();

        Assert.NotEmpty(knownMigrations);
        Assert.Equal(knownMigrations, appliedMigrations);
        Assert.Empty(await database.GetPendingMigrationsAsync());

        //__EFMigrationsHistory only exists if Migrate() ran (EnsureCreated() does not create it)
        var historyRows = await database
            .SqlQueryRaw<int>("SELECT COUNT(*) AS \"Value\" FROM \"__EFMigrationsHistory\"")
            .SingleAsync();
        Assert.Equal(knownMigrations.Count, historyRows);

        var tables = await database
            .SqlQueryRaw<string>("SELECT name AS \"Value\" FROM sqlite_master WHERE type = 'table'")
            .ToListAsync();
        string[] expectedTables =
            ["__EFMigrationsHistory", "Quotes", "Collections", "CollectionItems", "Users", "RefreshTokens"];
        foreach (var table in expectedTables)
        {
            Assert.Contains(table, tables);
        }
    }
}
