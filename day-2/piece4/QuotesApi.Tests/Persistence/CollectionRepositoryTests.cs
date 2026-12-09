using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using QuotesApi.Data;
using QuotesApi.Models;
using QuotesApi.Repositories;
using QuotesApi.Tests.Fakes;

namespace QuotesApi.Tests.Persistence;

[Collection(SqlServerCollection.Name)]
public sealed class CollectionRepositoryTests(SqlServerContainerFixture sqlServer) : IDisposable
{
    private readonly SqlServerTestDatabase _database = new(sqlServer.ConnectionString);
    private readonly CancellationToken _ct = CancellationToken.None;
    private readonly FakeClock _clock = new(new DateTimeOffset(2001, 2, 3, 4, 5, 6, TimeSpan.Zero));

    public void Dispose() => _database.Dispose();

    private static CollectionRepository Repository(AppDbContext context) =>
        new(context, NullLogger<CollectionRepository>.Instance);

    private async Task<int> SeedAsync(params int[] quoteIds)
    {
        await using var context = _database.CreateContext();
        var collection = new Collection("Favourites", "owner-1");
        foreach (var quoteId in quoteIds)
        {
            collection.AddItem(quoteId, _clock);
        }

        await Repository(context).AddAsync(collection, _ct);
        return collection.Id;
    }

    [Fact]
    public async Task AddAsync_PersistsCollectionAndOwnedItems()
    {
        var id = await SeedAsync(3, 1, 2);

        await using var context = _database.CreateContext();
        var loaded = await Repository(context).GetByIdAsync(id, _ct);

        Assert.NotNull(loaded);
        Assert.Equal("Favourites", loaded.Name);
        Assert.Equal("owner-1", loaded.OwnerId);
        Assert.Equal([1, 2, 3], loaded.Items.Select(i => i.QuoteId).Order());
        Assert.All(loaded.Items, item => Assert.NotEqual(default, item.AddedAt));
    }

    [Fact]
    public async Task UpdateAsync_PersistsAddedItem()
    {
        var id = await SeedAsync(1);
        DateTime addedAt;

        await using (var context = _database.CreateContext())
        {
            var repository = Repository(context);
            var collection = (await repository.GetByIdAsync(id, _ct))!;
            collection.AddItem(2, _clock);
            addedAt = collection.Items.Single(i => i.QuoteId == 2).AddedAt;
            await repository.UpdateAsync(collection, _ct);
        }

        await using var verify = _database.CreateContext();
        var loaded = (await Repository(verify).GetByIdAsync(id, _ct))!;
        Assert.Equal([1, 2], loaded.Items.Select(i => i.QuoteId).Order());
        Assert.Equal(addedAt, loaded.Items.Single(i => i.QuoteId == 2).AddedAt);
    }

    [Fact]
    public async Task UpdateAsync_PersistsRemovedItem()
    {
        var id = await SeedAsync(1, 2, 3);

        await using (var context = _database.CreateContext())
        {
            var repository = Repository(context);
            var collection = (await repository.GetByIdAsync(id, _ct))!;
            collection.RemoveItem(2);
            await repository.UpdateAsync(collection, _ct);
        }

        await using var verify = _database.CreateContext();
        var loaded = (await Repository(verify).GetByIdAsync(id, _ct))!;
        Assert.Equal([1, 3], loaded.Items.Select(i => i.QuoteId).Order());
        Assert.Equal(2, await verify.Set<Collection>()
            .SelectMany(c => c.Items).CountAsync(_ct));
    }

    [Fact]
    public async Task LoadedAggregate_StillEnforcesInvariants()
    {
        var id = await SeedAsync(Enumerable.Range(1, Collection.MaxItems).ToArray());

        await using var context = _database.CreateContext();
        var collection = (await Repository(context).GetByIdAsync(id, _ct))!;

        Assert.Equal(Collection.MaxItems, collection.Items.Count);
        Assert.Throws<DomainException>(() => collection.AddItem(5, _clock));
        Assert.Throws<DomainException>(() => collection.AddItem(999, _clock));
    }

    [Fact]
    public async Task DeleteAsync_RemovesCollectionAndItems()
    {
        var id = await SeedAsync(1, 2);

        await using (var context = _database.CreateContext())
        {
            var repository = Repository(context);
            var collection = (await repository.GetByIdAsync(id, _ct))!;
            await repository.DeleteAsync(collection, _ct);
        }

        await using var verify = _database.CreateContext();
        Assert.Null(await Repository(verify).GetByIdAsync(id, _ct));

        var remainingItems = await verify.Database
            .SqlQueryRaw<int>("SELECT COUNT(*) AS [Value] FROM CollectionItems")
            .SingleAsync(_ct);
        Assert.Equal(0, remainingItems);
    }

    [Fact]
    public async Task GetByIdAsync_WhenMissing_ReturnsNull()
    {
        await using var context = _database.CreateContext();

        Assert.Null(await Repository(context).GetByIdAsync(12345, _ct));
    }

    [Fact]
    public async Task UpdateAsync_WithDetachedAggregate_Throws()
    {
        await using var context = _database.CreateContext();
        var detached = new Collection("Detached", "owner-1");

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => Repository(context).UpdateAsync(detached, _ct));
    }
}
