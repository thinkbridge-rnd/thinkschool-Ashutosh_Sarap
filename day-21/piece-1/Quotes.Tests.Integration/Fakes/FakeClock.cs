using QuotesApi.Interfaces;

namespace Quotes.Tests.Integration.Fakes;

//Always returns the same instant, so anything the app stamps with IClock is predictable
public sealed class FakeClock(DateTimeOffset utcNow) : IClock
{
    public DateTimeOffset UtcNow { get; } = utcNow;
}
