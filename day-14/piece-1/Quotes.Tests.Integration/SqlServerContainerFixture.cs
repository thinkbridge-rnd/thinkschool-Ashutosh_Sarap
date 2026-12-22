using Testcontainers.MsSql;

namespace Quotes.Tests.Integration;

//One SQL Server 2022 container for the whole test run. xUnit starts it before the first test
//in the "SQL Server" collection and disposes it (stopping and removing the container) after the last.
public sealed class SqlServerContainerFixture : IAsyncLifetime
{
    private readonly MsSqlContainer _container =
        new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest").Build();

    //Points at the container's "master" database, on the random host port Testcontainers mapped
    public string ConnectionString => _container.GetConnectionString();

    public Task InitializeAsync() => _container.StartAsync();

    public Task DisposeAsync() => _container.DisposeAsync().AsTask();
}

//Every test class that needs the database joins this collection, so they all share the one container
[CollectionDefinition(Name)]
public sealed class SqlServerCollection : ICollectionFixture<SqlServerContainerFixture>
{
    public const string Name = "SQL Server";
}
