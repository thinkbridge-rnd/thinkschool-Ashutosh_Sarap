# Protecting the app when Redis has problems

## What was done

Redis is a fast helper that remembers pages of quotes. We put a safety layer (Polly) in front of it. If Redis breaks, the app stops waiting for it and reads from the database.

## Where

- `QuotesApi/Extensions/ResilientRedisCache.cs` (new): the safety layer
- `QuotesApi/Extensions/InfrastructureExtensions.cs` (changed): turns it on when Redis is configured
- `QuotesApi.Tests/Extensions/ResilientRedisCacheTests.cs` (new): the proof
- `POLLY_REDIS.md` (new): this page

## Why, and why Redis

Without protection, every request can wait for a broken Redis. Redis is a good choice because the app can work without it: the database has the real data.

## How it works

```
Request for a page
      |
  1. Bulkhead
      |
  2. Retry
      |
  3. Circuit breaker
      |
  4. Timeout
      |
    Redis
```

1. **Bulkhead:** 50 calls at once, 50 more may wait, the rest are refused.
2. **Retry:** tries up to 2 more times, after about 100 ms and then 200 ms.
3. **Circuit breaker:** if at least half the calls fail (minimum 4 in 30 seconds), stops calling Redis for 10 seconds, then tests it with one call.
4. **Timeout:** gives up on each try after 1 second.

## Why retrying is safe

Reading twice changes nothing. Saving the same page twice, or removing it twice, gives the same result as once. Adding a quote to the database is not retried here.

## What could break it

- If a quote is added or deleted while the circuit is open, Redis is not told. Old pages can show for up to 5 minutes, mainly on other copies of the app or after a restart.
- The first few requests are still slow (about 3 seconds in our trial), until the circuit opens.
- While Redis is down, the database does more work.
- Each copy of the app has its own circuit.

## Proof

The pipeline (log callbacks shortened):

```csharp
new ResiliencePipelineBuilder()
    .AddConcurrencyLimiter(permitLimit: 50, queueLimit: 50)
    .AddRetry(new RetryStrategyOptions
    {
        ShouldHandle = redisFailures,
        MaxRetryAttempts = 2,
        BackoffType = DelayBackoffType.Exponential,
        Delay = TimeSpan.FromMilliseconds(100)
    })
    .AddCircuitBreaker(new CircuitBreakerStrategyOptions
    {
        ShouldHandle = redisFailures,
        FailureRatio = 0.5,
        MinimumThroughput = 4,
        SamplingDuration = TimeSpan.FromSeconds(30),
        BreakDuration = TimeSpan.FromSeconds(10),
        OnOpened = ...,     // logs "Redis circuit OPENED"
        OnHalfOpened = ..., // logs "Redis circuit HALF-OPEN"
        OnClosed = ...      // logs "Redis circuit CLOSED"
    })
    .AddTimeout(TimeSpan.FromSeconds(1))
    .Build();
```

Real output from the test run:

```
Passed QuotesApi.Tests.Extensions.ResilientRedisCacheTests.Circuit_opens_under_sustained_failure_and_recovers [11 s]
Standard Output Messages:
[Warning] Redis circuit OPENED
[Information] Redis circuit HALF-OPEN
[Information] Redis circuit CLOSED
```

## Try it by hand

Use a new page number each time, because pages are also kept in memory for 1 minute.

1. Start the app and Redis. Open `/api/quotes?page=1`.
2. Stop Redis: `docker stop quotes-redis`
3. Open pages 2, 3 and 4. They still load. The log says `OPENED`.
4. Start Redis: `docker start quotes-redis`
5. Wait 15 seconds and open page 5. The log says `HALF-OPEN`, then `CLOSED`.
