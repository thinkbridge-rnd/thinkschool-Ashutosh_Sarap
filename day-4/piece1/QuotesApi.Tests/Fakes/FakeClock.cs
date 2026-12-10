using QuotesApi.Interfaces;

namespace QuotesApi.Tests.Fakes;

//Test clock whose current time is set by the test instead of the system
public sealed class FakeClock(DateTimeOffset utcNow) : IClock
{
    public DateTimeOffset UtcNow { get; set; } = utcNow;

    public void Advance(TimeSpan duration) => UtcNow += duration;
}
