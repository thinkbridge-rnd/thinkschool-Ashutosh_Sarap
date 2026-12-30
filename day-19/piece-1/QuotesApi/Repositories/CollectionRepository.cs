using Microsoft.EntityFrameworkCore;
using QuotesApi.Data;
using QuotesApi.Models;

namespace QuotesApi.Repositories;

public sealed class CollectionRepository(
    AppDbContext dbContext,
    ILogger<CollectionRepository> logger) : ICollectionRepository
{
    public async Task<Collection?> GetByIdAsync(
        int id,
        CancellationToken cancellationToken)
    {
        //Owned items are loaded automatically with their owner
        var collection = await dbContext.Collections
            .FirstOrDefaultAsync(item => item.Id == id, cancellationToken);

        logger.LogDebug(
            "Collection lookup for {CollectionId} returned {Found}",
            id,
            collection is not null);

        return collection;
    }

    public async Task AddAsync(
        Collection collection,
        CancellationToken cancellationToken)
    {
        await dbContext.Collections.AddAsync(collection, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);

        logger.LogInformation("Created collection {CollectionId}", collection.Id);
    }

    public async Task UpdateAsync(
        Collection collection,
        CancellationToken cancellationToken)
    {
        //The aggregate was loaded by GetByIdAsync on this scoped context, so the
        //change tracker already holds every item added or removed via the root.
        if (dbContext.Entry(collection).State == EntityState.Detached)
        {
            throw new InvalidOperationException(
                "Collection must be loaded through this repository before it is updated.");
        }

        await dbContext.SaveChangesAsync(cancellationToken);

        logger.LogInformation("Updated collection {CollectionId}", collection.Id);
    }

    public async Task DeleteAsync(
        Collection collection,
        CancellationToken cancellationToken)
    {
        dbContext.Collections.Remove(collection);
        await dbContext.SaveChangesAsync(cancellationToken);

        logger.LogInformation("Deleted collection {CollectionId}", collection.Id);
    }
}
