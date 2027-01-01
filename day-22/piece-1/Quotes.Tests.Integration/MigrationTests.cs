using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using QuotesApi.Data;

namespace Quotes.Tests.Integration;

[Collection(SqlServerCollection.Name)]
public class MigrationTests(SqlServerContainerFixture sqlServer)
{
    [Fact]
    public async Task Startup_AppliesAllMigrations_AndCreatesApplicationTables()
    {
        //Accessing Services starts the app, and Program.cs runs Database.MigrateAsync() at startup
        using var factory = new QuotesWebApplicationFactory(sqlServer.ConnectionString);
        using var scope = factory.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<AppDbContext>().Database;

        //The app is connected to the Testcontainers SQL Server 2022 instance, on this test's own database
        var version = await database.SqlQueryRaw<string>("SELECT @@VERSION AS [Value]").SingleAsync();
        Assert.StartsWith("Microsoft SQL Server 2022", version);
        Assert.Equal(
            new SqlConnectionStringBuilder(sqlServer.ConnectionString).DataSource,
            new SqlConnectionStringBuilder(database.GetConnectionString()).DataSource);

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
            .SqlQueryRaw<string>("SELECT TABLE_NAME AS [Value] FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_TYPE = 'BASE TABLE'")
            .ToListAsync();
        string[] expectedTables =
            ["__EFMigrationsHistory", "Quotes", "Collections", "CollectionItems", "Users", "RefreshTokens", "ProcessedMessages", "OutboxMessages"];
        foreach (var table in expectedTables)
        {
            Assert.Contains(table, tables);
        }
    }
}
