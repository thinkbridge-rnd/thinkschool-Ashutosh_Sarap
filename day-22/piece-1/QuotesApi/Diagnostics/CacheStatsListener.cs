using System.Collections.Concurrent;
using System.Diagnostics.Tracing;

namespace QuotesApi.Diagnostics;

//Totals since startup, for this app instance only
public sealed record CacheStats(
    long Requests,
    long L1Hits,
    long L2Hits,
    long StampedeJoins,
    long FactoryExecutions,
    double HitRatePercent,
    long SqlCommands);

//Reads the counters HybridCache itself publishes, the same ones "dotnet-counters" shows.
//They arrive once a second, so wait about two seconds after a test before reading them.
public sealed class CacheStatsListener : EventListener
{
    private readonly ConcurrentDictionary<string, long> _counters = new();

    protected override void OnEventSourceCreated(EventSource eventSource)
    {
        if (eventSource.Name == "Microsoft-Extensions-HybridCache")
        {
            //Critical: only the counters, not one event per cache lookup
            EnableEvents(
                eventSource,
                EventLevel.Critical,
                EventKeywords.None,
                new Dictionary<string, string?> { ["EventCounterIntervalSec"] = "1" });
        }
    }

    protected override void OnEventWritten(EventWrittenEventArgs eventData)
    {
        if (eventData.EventName == "EventCounters"
            && eventData.Payload?[0] is IDictionary<string, object?> counter
            && counter["Name"] is string name
            && counter.TryGetValue("Mean", out var value))
        {
            _counters[name] = Convert.ToInt64(value);
        }
    }

    public CacheStats GetStats()
    {
        var l1Hits = _counters.GetValueOrDefault("total-local-cache-hits");
        var l1Misses = _counters.GetValueOrDefault("total-local-cache-misses");
        var joins = _counters.GetValueOrDefault("total-stampede-joins");
        var factoryExecutions = _counters.GetValueOrDefault("total-data-query");

        //An L1 miss either joins a running lookup, is answered by Redis, or runs the factory.
        //"total-distributed-cache-hits" is not used: it also counts entries that Redis returned but
        //HybridCache then rejected because their tag was invalidated.
        var l2Hits = Math.Max(0, l1Misses - joins - factoryExecutions);

        //Joins waited for a lookup, so they are requests but not hits
        var requests = l1Hits + l1Misses;
        var hitRate = requests == 0 ? 0 : 100.0 * (l1Hits + l2Hits) / requests;

        return new CacheStats(
            requests, l1Hits, l2Hits, joins, factoryExecutions,
            Math.Round(hitRate, 3), SqlCommandCounter.Instance.Count);
    }
}
