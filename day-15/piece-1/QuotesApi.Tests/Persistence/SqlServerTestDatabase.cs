using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using QuotesApi.Data;

namespace QuotesApi.Tests.Persistence;

//A new, uniquely named database on the shared SQL Server container that lives as long as this
//object. The schema is created by the real migrations, so they are exercised too.
public sealed class SqlServerTestDatabase : IDisposable
{
    public SqlServerTestDatabase(string sqlServerConnectionString)
    {
        ConnectionString = new SqlConnectionStringBuilder(sqlServerConnectionString)
        {
            InitialCatalog = $"QuotesApiTest_{Guid.NewGuid():N}"
        }.ConnectionString;

        using var context = CreateContext();
        context.Database.Migrate();
    }

    public string ConnectionString { get; }

    //Each call returns a fresh context, so reads never hit the change tracker of a previous write
    public AppDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlServer(ConnectionString)
            .Options);

    public void Dispose()
    {
        using var context = CreateContext();
        context.Database.EnsureDeleted();
    }
}
