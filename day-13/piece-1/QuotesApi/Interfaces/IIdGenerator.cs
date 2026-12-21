//Interface for generating new unique identifiers.
namespace QuotesApi.Interfaces;
public interface IIdGenerator
{
    Guid NewId();
}
