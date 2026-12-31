# HybridCache and stampede protection in the Quotes API

This describes the Day 21 project. All paths are relative to `day-21/piece-1/` unless stated otherwise.
Every number here was measured on 2026-12-31 on one laptop. Anything not measured says **NOT MEASURED**.

**In short:** `GET /api/quotes` now answers from memory, then Redis, then SQL Server. At 50 connections, quote
queries fell from about 8,800 per second to 0 once the cache was warm. When 100 requests hit an empty cache at the same moment,
SQL Server ran 2 queries instead of 200.

## A. What problem were we solving?

Every `GET /api/quotes?page=1&size=10` ran two SQL queries: a `COUNT` for `TotalCount` and a `SELECT` for the page.
Quotes change rarely, so 1,000 readers in a row caused 2,000 queries that all returned the same answer.

A simple cache fixes that but creates a new problem, the **cache stampede**.

> A café keeps a pot of coffee ready, and customers are served instantly. The pot runs out just as 100 people
> walk in. If every one of them starts brewing their own pot, the kitchen collapses. The sensible way: one person
> brews, 99 wait a moment, and everyone drinks from the same pot.

The pot is the cache entry, brewing is the database query, and the pot running out is the entry expiring. Stampede
protection is the rule "one person brews".

## B. What is HybridCache?

`HybridCache` is Microsoft's caching library (`Microsoft.Extensions.Caching.Hybrid`). It combines two levels:

| Level | Where | Speed | Shared between instances? | Survives an app restart? |
|---|---|---|---|---|
| **L1** | This process's memory | Fastest, no network | No | No |
| **L2** | Redis | One network call | Yes | Yes |

It looks in L1, then L2, and only then runs your code (the *factory*), which queries the database. The result is
stored in both levels.

We use both because each covers the other's weakness. L1 makes repeat reads very fast. L2 means a restarted or
newly started instance does not have to begin by querying SQL Server.

## C. Architecture and request flow

```mermaid
flowchart TD
    A["GET /api/quotes?page=1&size=10"] --> V{"page and size valid?"}
    V -- no --> E["400 validation problem"]
    V -- yes --> B["Look up quotes:page:1:size:10"]
    B --> C{"In L1 memory?"}
    C -- "L1 hit" --> R["200 OK"]
    C -- miss --> D{"In L2 Redis, not expired or invalidated?"}
    D -- "L2 hit" --> F["Copy to L1"] --> R
    D -- "cache miss" --> G["Factory: GetQuotesHandler"]
    G --> H[("SQL Server: COUNT + page SELECT")]
    H --> I["Store in L1"]
    I --> R
    I -. "in the background" .-> J["Store in L2"]
```

Concurrent misses for the same key, inside one app instance:

```mermaid
sequenceDiagram
    participant R1 as Request 1
    participant R2 as Requests 2 to 100
    participant H as HybridCache
    participant DB as SQL Server
    R1->>H: GetOrCreateAsync(key)
    Note over H: Miss, start the factory
    R2->>H: GetOrCreateAsync(same key)
    Note over H: Already running, join it
    H->>DB: COUNT + page SELECT (once)
    DB-->>H: rows
    H-->>R1: result
    H-->>R2: same result
```

## D. Files changed

| File | What changed | Why / responsibility |
|---|---|---|
| `QuotesApi/QuotesApi.csproj` | Added `Microsoft.Extensions.Caching.Hybrid` 10.11.1 and `Microsoft.Extensions.Caching.StackExchangeRedis` 10.0.16 | HybridCache itself, and the Redis L2 it uses |
| `QuotesApi/Extensions/InfrastructureExtensions.cs` | Registers Redis, HybridCache and the SQL command counter | The project's existing place for infrastructure registration |
| `QuotesApi/Endpoints/QuoteEndpoints.cs` | GET reads through the cache; POST and DELETE invalidate it | Owns the cache key, tag, expiry and invalidation |
| `QuotesApi/Models/QuoteDtos.cs` | `[ImmutableObject(true)]` on `PagedQuotesResponse` | Lets L1 share one object. The JSON is unchanged |
| `QuotesApi/Endpoints/PerformanceEndpoint.cs` | Added `GET /api/performance/cache-stats` | Shows the counters. Development only, like the other endpoints there |
| `QuotesApi/Diagnostics/CacheStatsListener.cs` | New | Reads HybridCache's own counters and calculates the hit rate |
| `QuotesApi/Diagnostics/SqlCommandCounter.cs` | New | Counts SQL commands sent by EF Core |
| `QuotesApi/appsettings.json` | Empty `ConnectionStrings:Redis` | Shows the setting exists. Empty means "no Redis" |
| `QuotesApi/appsettings.Development.json` | Local Redis address and timeouts | Local development. No secret in it |
| `Quotes.Tests.Integration/QuoteCacheTests.cs` | New, 3 tests | Invalidation, one query for 50 concurrent requests, first caller disconnecting |
| `HYBRIDCACHE_IMPLEMENTATION.md` (Git root) | New | This document |

**Why is the cache in the endpoint, not the handler or repository?** The benchmarks construct `GetQuotesHandler` by
hand and `OutboxTests` constructs `QuoteRepository` by hand. New constructor parameters would break both, and the
benchmark would start measuring the cache instead of the query.

## E. Important code explained

### Registration and Redis configuration

```csharp
var redisConnectionString = configuration.GetConnectionString("Redis");
if (!string.IsNullOrWhiteSpace(redisConnectionString))
{
    services.AddStackExchangeRedisCache(options =>
    {
        options.Configuration = redisConnectionString;
        options.InstanceName = "quotes-api:";
    });
}

services.AddHybridCache();
```

`AddStackExchangeRedisCache` registers an `IDistributedCache`, and HybridCache uses it as L2 automatically. With no
connection string, HybridCache runs with L1 only. The automated tests rely on that. `InstanceName` prefixes every
Redis key, so another app on the same Redis cannot collide with ours.

### Cache key, GetOrCreateAsync and stampede protection

```csharp
var response = await cache.GetOrCreateAsync(
    $"quotes:page:{page}:size:{size}",
    async token =>
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var sender = scope.ServiceProvider.GetRequiredService<ISender>();
        return await sender.Send(new GetQuotesQuery(page, size), token);
    },
    QuotesCacheOptions,
    [QuotesCacheTag],
    cancellationToken);
```

- **Key.** Everything that changes the answer must be in the key. Here that is `page` and `size`. The response is
  the same for every user, so no user id is needed.
- **Factory.** The second argument runs only on a full miss.
- **Stampede protection.** There is no lock in our code. `GetOrCreateAsync` sees that the same key is already being
  loaded and makes later callers wait for that result.
- **Why a new scope?** A shared factory can outlive the request that started it. If request 1 disconnects while 99
  others wait, ASP.NET Core disposes request 1's `DbContext`, and the shared query would fail for everyone. The
  factory therefore has its own scope. `GetQuotes_FirstCallerDisconnects_OtherCallersStillGetTheResult` covers this,
  and it does fail when the scope is removed.
- **Why `token`, not `cancellationToken`, inside?** `cancellationToken` belongs to one request. HybridCache cancels
  `token` only when nobody is waiting any more.

### Expiration

```csharp
private static readonly HybridCacheEntryOptions QuotesCacheOptions = new()
{
    Expiration = TimeSpan.FromMinutes(5),
    LocalCacheExpiration = TimeSpan.FromMinutes(1)
};
```

An entry lives at most 5 minutes in total, and at most 1 minute in L1. After that minute the next request copies it
from Redis again, without SQL. L1 is shorter because invalidation does not reach other instances' memory (section I).

### Tag

Every page is stored with the tag `quotes`. One `RemoveByTagAsync("quotes")` invalidates all pages and sizes, so we
never need to work out which pages a change affected.

## F. Cache invalidation

Creating or deleting a quote changes `TotalCount` on **every** page and can shift items between pages. Without
invalidation, a user could add a quote and not see it, or see a deleted one, for up to 5 minutes.

```csharp
var createdQuote = await sender.Send(command, cancellationToken);
await InvalidateQuotesCacheAsync(cache, loggerFactory);
```

DELETE does the same, but only if a quote was really deleted. The order matters: invalidating *before* the commit
would let another request reload the old data and cache it again.

```csharp
try
{
    await cache.RemoveByTagAsync(QuotesCacheTag);
}
catch (Exception exception)
{
    loggerFactory.CreateLogger(typeof(QuoteEndpoints))
        .LogError(exception, "Could not invalidate cached quotes in Redis");
}
```

- **Failures are logged, not thrown.** `RemoveByTagAsync` throws if Redis is down. The quote is already saved, so a
  500 would invite a retry and a duplicate quote.
- **No cancellation token.** A client that disconnects after the commit must not prevent the invalidation.
- **Nothing is deleted from Redis.** HybridCache records "tag `quotes` was invalidated at time T" and ignores
  entries created before T.

Writes that bypass these endpoints, such as a manual SQL `UPDATE`, do not invalidate anything.

## G. Performance testing

### Setup

Bombardier, SQL Server LocalDB 2025, Redis 7 in Docker and the API all ran on the same Windows 11 laptop, so they
competed for CPU. Compare before with after, but do not read the numbers as production capacity. The dataset was the
existing `QuotesApi` database (133 rows, 3 soft-deleted). Each run followed a 500-request warm-up. "Before" is a
build of the original commit.

```powershell
bombardier -c 50 -d 10s -l "http://localhost:5013/api/quotes?page=1&size=10"
```

Bombardier cannot see SQL, so quote queries were read from SQL Server before and after each run (query in section H).
This works identically with and without the cache.

### Before and after: 50 connections, 10 s, 3 runs

Release build, EF Core command logging off, the final settings:

| Run | Requests/sec | Avg ms | p50 ms | p95 ms | p99 ms | 2xx | Errors | Quote SQL/sec |
|---|---|---|---|---|---|---|---|---|
| Before 1 | 2,908 | 17.18 | 15.45 | 29.09 | 49.68 | 29,110 | 0 | 5,816 |
| Before 2 | 4,401 | 11.34 | 9.80 | 21.34 | 37.91 | 44,088 | 0 | 8,801 |
| Before 3 | 4,506 | 11.08 | 10.21 | 19.05 | 26.66 | 45,084 | 0 | 9,011 |
| After 1 | 24,271 | 2.05 | 1.73 | 4.88 | 7.32 | 242,728 | 0 | 0 * |
| After 2 | 37,337 | 1.33 | 1.13 | 3.13 | 4.62 | 373,397 | 0 | 0 |
| After 3 | 32,831 | 1.52 | 1.30 | 3.27 | 4.70 | 328,343 | 0 | 0 |

\* SQL Server's figure was -2 here because it dropped a cached plan and its counter with it. The app's own SQL counter
did not move during any of the three runs.

| Median of 3 runs | Before | After | Change |
|---|---|---|---|
| Requests/sec | 4,401 | 32,831 | 7.5 times higher |
| Average latency | 11.34 ms | 1.52 ms | -87% |
| p50 | 10.21 ms | 1.30 ms | -87% |
| p95 | 21.34 ms | 3.27 ms | -85% |
| p99 | 37.91 ms | 4.70 ms | -88% |
| Quote SQL/sec | 8,801 | 0 | -100% while warm |
| Quote SQL per request | 2.000 | 0 while warm | |

**Cache hit rate:** 944,968 of 944,969 requests (99.9999%), counted from startup and including the first miss. That
is a best case: one key, no writes, and under a minute of traffic. Expect lower with many pages or frequent writes.
**The hit rate for real traffic is NOT MEASURED.**

**Database load over time:** a hot page still costs about 2 queries every 5 minutes, and again after each write.

### Cold cache: stampede protection

The API was restarted and Redis flushed before every round. A script opened all connections first and then sent all
requests at once.

| Test | Requests | HTTP 200 | Different bodies | Factory runs | Waited for another request | Quote SQL |
|---|---|---|---|---|---|---|
| Before, 2 rounds | 100 | 100 | 1 | no cache | no cache | **200** each |
| After, 3 rounds | 100 | 100 | 1 | 1 each | 99 each | **2** each |
| After, 1 round | 50 | 50 | 1 | 1 | 49 | **2** |

One factory run is two SQL commands, which is why the two are counted separately. This proves protection **inside one
instance** only.

### Problems found in the existing app

- **Earlier timeouts: not reproduced.** No run at 50 connections failed. At 500 connections the first uncached run
  reached p99 = 1,635 ms and max = 2,211 ms. Bombardier gives up after 2 seconds by default, so a slightly busier
  machine could plausibly show timeouts. That is an explanation, not a confirmed cause.
- **Logging is expensive.** Development logs every SQL command at `Debug`. With a Debug build, two runs
  wrote 276 MB of log and reached 1,799 and 2,421 requests/sec before caching, and 27,729 and 41,873 after. Build
  type and logging were not separated, so their individual shares are **NOT MEASURED**.
- **Runs vary.** The first run is usually the slowest, and identical runs differed by up to about 80%. Always compare several.

500 connections, 8 s per run:

| Run | Requests/sec | p50 ms | p95 ms | p99 ms | Errors | Quote SQL/sec |
|---|---|---|---|---|---|---|
| Before 1 | 4,057 | 110.58 | 167.01 | 1,635.28 | 0 | 8,116 |
| Before 2 | 5,057 | 95.42 | 135.14 | 312.46 | 194 refused | 10,065 |
| Before, Debug build and logging | 1,467 | 321.18 | 519.57 | 1,662.17 | 11 refused | NOT MEASURED (counter was reset) |
| After 1 | 17,381 | 26.88 | 46.69 | 61.05 | 0 | 0 |
| After 2 | 31,045 | 15.80 | 21.97 | 32.22 | 136 refused | 0 |

"Refused" means Windows rejected the TCP connection, so the request never reached the API. It happens with and
without the cache, and caching does not fix it. The "After" runs here used the default Redis timeouts.

### Functional checks

| Check | Result |
|---|---|
| Create, then list; delete, then list | Fresh data both times |
| 401 without token, 404 unknown quote, 400 bad page | Unchanged |
| New process with Redis filled | 1 L2 hit, no factory run |
| L1 expiry (62 s) | 1 L2 hit, no SQL |
| Full expiry (5 minutes) | At 200 s: 1 L2 hit, no SQL. At 304 s: 1 factory run, 2 SQL commands |
| Redis stopped | All requests succeed, misses take about 1 s (section I) |
| Integration, API, domain and BFF test projects | 48 + 111 + 6 + 14 passed |
| `Quotes.Tests.Unit` | 77 passed, **4 failed. The same 4 fail on the original commit.** They are `Quote.Create` author validation tests |

## H. How to run locally

**1. Start Redis** (Docker):

```powershell
docker run -d --name quotes-redis -p 6379:6379 redis:7-alpine   # first time
docker start quotes-redis                                       # later
docker exec quotes-redis redis-cli ping                         # PONG
```

**2. Connection string.** Development already points to `localhost:6379`. Override it with an environment variable:

```powershell
$env:ConnectionStrings__Redis = "localhost:6379,abortConnect=false,connectTimeout=1000,syncTimeout=500,asyncTimeout=500"
```

If Redis needs a password, keep it in user secrets, or in Key Vault as `ConnectionStrings--Redis`. Never commit it.
Keep the timeout options too (section I).

**3. Start the API** from `day-21/piece-1/QuotesApi`, without the expensive SQL logging:

```powershell
${env:Serilog__MinimumLevel__Override__Microsoft.EntityFrameworkCore.Database.Command} = "Warning"
dotnet run -c Release --launch-profile http
```

**4. Load tests.** Keep the quotes, because `&` is special in PowerShell:

```powershell
# Throughput. Run it several times and ignore the first.
bombardier -c 50 -d 10s -l "http://localhost:5013/api/quotes?page=1&size=10"

# Stampede: empty Redis, restart the API (that empties L1), then send 100 requests at once
docker exec quotes-redis redis-cli FLUSHDB
bombardier -c 100 -n 100 -l "http://localhost:5013/api/quotes?page=1&size=10"
```

`FLUSHDB` deletes everything in that Redis database, so only use it on your local one. With Bombardier, late requests
may show as L1 hits instead of joins. `factoryExecutions` should be 1 either way.

**5. Metrics.** Wait two seconds, then:

```powershell
curl.exe http://localhost:5013/api/performance/cache-stats
```

| Field | Meaning |
|---|---|
| `requests` | Cache lookups |
| `l1Hits`, `l2Hits` | Answered from memory or Redis |
| `stampedeJoins` | Waited for another request's lookup. **Not** counted as a hit |
| `factoryExecutions` | Times the database had to be asked |
| `hitRatePercent` | (`l1Hits` + `l2Hits`) / `requests` |
| `sqlCommands` | All EF Core commands in the app, including startup migrations and logins |

How accurate is it? The figures are HybridCache's own counters, not a guess from missing SQL. `l2Hits` is calculated
as L1 misses minus joins minus factory runs, because HybridCache's Redis hit counter includes entries it then rejects
as invalidated. A request cancelled during its Redis lookup would be counted as an L2 hit. Totals are for one
instance, reset on restart, update once a second, and would include any other HybridCache use added later.

To count quote queries from SQL Server itself, run this before and after a test and subtract:

```sql
SELECT SUM(qs.execution_count)
FROM sys.dm_exec_query_stats qs
CROSS APPLY sys.dm_exec_sql_text(qs.sql_handle) t
WHERE t.text LIKE '%FROM \[Quotes\]%' ESCAPE '\' AND t.text NOT LIKE '%dm_exec%';
```

A negative or odd result means SQL Server dropped a cached plan. Repeat the run.

## I. What can break this implementation?

| Scenario | What happens | What to check |
|---|---|---|
| **Redis unavailable** | Requests succeed. L1 hits stay fast. Each miss, POST and DELETE takes about 1 s. The first request after starting the API without Redis took 3.7 s. It recovers by itself | `Cache backend read failure` in the log, `docker ps` |
| **Redis timeout** | Treated as a miss. With the client's default timeouts a miss took about **6 s**, so keep `asyncTimeout=500` and the others in every environment | The connection string |
| **Cache expiration** | The next request reloads. Concurrent ones wait for it | `factoryExecutions` |
| **App restart** | L1 is lost, Redis answers. Without Redis, one factory run per page | `l2Hits` |
| **Stale data** | See the three cases below | Compare the API with SQL Server |
| **Incorrect cache key** | If someone adds a filter such as `author` but not to the key, users get each other's results | Every input that changes the response is in the key |
| **High-cardinality keys** | Each page and size pair is an entry, and the endpoint is anonymous. A caller looping over pages fills memory and Redis for up to 1 and 5 minutes | Memory, `DBSIZE` in Redis |
| **Several instances** | Each runs its own factory: 10 cold instances can mean 10 runs. Invalidation is not immediate on the others | Number of replicas |
| **Different keys at once** | Not coordinated: 50 cold pages mean 50 factory runs, 100 queries | `factoryExecutions` compared with distinct pages |

### When can data still be stale?

1. **Another instance.** Tested with two instances: after a POST on A, A was correct at once while B still returned
   the old list. B was correct when checked again 62 seconds later, because A had put the new page in Redis. If no
   instance had, B could reuse the old Redis entry until its 5 minutes end, since HybridCache reads a tag's invalidation
   time from Redis only once per process. **`infra/resources.bicep` allows 10 replicas, so this applies in Azure.**
2. **A read that is already running.** If a query reads the old rows, a write then commits and invalidates, and the
   query finishes afterwards, HybridCache keeps the old result as if it were new. Confirmed with a small test program.
   The window is only as long as one query, but the result can last up to 5 minutes.
3. **Redis down during a write.** The writing instance is correct. Other or restarted instances can use the old Redis
   entry until it expires.

In all three, the 5-minute expiry is the upper limit. If that is too long, lower `Expiration`.

### Azure

No Redis is defined in `infra/`. If deployed as it is, the API uses L1 only: each replica caches separately, and a
write on one replica stays invisible on the others for up to 1 minute. Behaviour in Azure is **NOT MEASURED**.

## J. What could be improved later?

1. **Provision Redis in `infra/`** before relying on the cache with several replicas.
2. **Tell other instances about invalidations**, for example with Redis pub/sub, if a minute of staleness is too much.
3. **Limit memory or the maximum page** if crawlers start requesting many different pages.
4. **Send the cache counters to Application Insights.** Today they are visible only in Development.
5. **Turn off `Debug` SQL logging by default in Development**, or accept that local load tests need the override.
