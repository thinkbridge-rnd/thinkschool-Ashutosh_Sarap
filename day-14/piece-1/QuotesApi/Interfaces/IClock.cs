//Interface for a clock that provides the current time in UTC.
namespace QuotesApi.Interfaces;
public interface IClock
{
    DateTimeOffset UtcNow { get; }
}
