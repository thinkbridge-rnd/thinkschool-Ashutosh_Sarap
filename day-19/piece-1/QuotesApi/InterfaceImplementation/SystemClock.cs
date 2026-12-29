using QuotesApi.Interfaces;

namespace QuotesApi.InterfaceImplementation;

public class SystemClock : IClock
{
    public DateTimeOffset UtcNow
    {
        get
        {
            return DateTimeOffset.UtcNow;
        }
    }
}