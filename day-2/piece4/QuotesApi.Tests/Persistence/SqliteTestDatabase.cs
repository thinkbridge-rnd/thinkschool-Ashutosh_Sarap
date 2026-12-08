using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using QuotesApi.Data;

namespace QuotesApi.Tests.Persistence;

//An in-memory SQLite database (same provider as production) that lives as long as this object.
//The schema is created by the real migrations, so they are exercised too.
public sealed class SqliteTestDatabase : IDisposable
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");

    public SqliteTestDatabase()
    {
        _connection.Open();
        using var context = CreateContext();
        context.Database.Migrate();
    }

    public SqliteConnection Connection => _connection;

    //Each call returns a fresh context, so reads never hit the change tracker of a previous write
    public AppDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(_connection)
            .Options);

    public void Dispose() => _connection.Dispose();
}
