using QuotesApi.Models;

namespace QuotesApi.Repositories;

public interface ICollectionRepository
{
    //Returns a tracked aggregate, including its items
    Task<Collection?> GetByIdAsync(int id, CancellationToken cancellationToken);

    Task AddAsync(Collection collection, CancellationToken cancellationToken);

    //Persists changes made through the aggregate's methods
    Task UpdateAsync(Collection collection, CancellationToken cancellationToken);

    Task DeleteAsync(Collection collection, CancellationToken cancellationToken);
}
