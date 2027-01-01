using Microsoft.Extensions.Caching.Distributed;
using Polly;
using Polly.CircuitBreaker;
using Polly.Retry;
using Polly.Timeout;
using StackExchange.Redis;

namespace QuotesApi.Extensions;

//Puts one Polly pipeline in front of Redis. HybridCache only uses the async methods.
public sealed class ResilientRedisCache : IDistributedCache
{
    private readonly IDistributedCache _redis;
    private readonly ResiliencePipeline _pipeline;

    public ResilientRedisCache(IDistributedCache redis, ILogger<ResilientRedisCache> logger)
    {
        _redis = redis;

        //Only "Redis is down or slow". BrokenCircuitException is not here, so an open circuit is not retried.
        var redisFailures = new PredicateBuilder()
            .Handle<RedisException>()
            .Handle<TimeoutException>()
            .Handle<TimeoutRejectedException>();

        //Outermost first
        _pipeline = new ResiliencePipelineBuilder()
            //Bulkhead
            .AddConcurrencyLimiter(permitLimit: 50, queueLimit: 50)
            //Safe to retry: reading, writing the same value or removing a key twice ends in the same state
            .AddRetry(new RetryStrategyOptions
            {
                ShouldHandle = redisFailures,
                MaxRetryAttempts = 2,
                BackoffType = DelayBackoffType.Exponential,
                Delay = TimeSpan.FromMilliseconds(100)
            })
            //Inside the retry, so every attempt counts
            .AddCircuitBreaker(new CircuitBreakerStrategyOptions
            {
                ShouldHandle = redisFailures,
                FailureRatio = 0.5,
                MinimumThroughput = 4,
                SamplingDuration = TimeSpan.FromSeconds(30),
                BreakDuration = TimeSpan.FromSeconds(10),
                OnOpened = _ =>
                {
                    logger.LogWarning("Redis circuit OPENED");
                    return default;
                },
                OnHalfOpened = _ =>
                {
                    logger.LogInformation("Redis circuit HALF-OPEN");
                    return default;
                },
                OnClosed = _ =>
                {
                    logger.LogInformation("Redis circuit CLOSED");
                    return default;
                }
            })
            //Innermost, so it limits each attempt
            .AddTimeout(TimeSpan.FromSeconds(1))
            .Build();
    }

    //Redis calls do not stop when their token is cancelled, so WaitAsync stops waiting for them instead
    public async Task<byte[]?> GetAsync(string key, CancellationToken token = default) =>
        await _pipeline.ExecuteAsync(
            async ct => await _redis.GetAsync(key, ct).WaitAsync(ct), token);

    public async Task SetAsync(
        string key, byte[] value, DistributedCacheEntryOptions options, CancellationToken token = default) =>
        await _pipeline.ExecuteAsync(
            async ct => await _redis.SetAsync(key, value, options, ct).WaitAsync(ct), token);

    public async Task RefreshAsync(string key, CancellationToken token = default) =>
        await _pipeline.ExecuteAsync(
            async ct => await _redis.RefreshAsync(key, ct).WaitAsync(ct), token);

    public async Task RemoveAsync(string key, CancellationToken token = default) =>
        await _pipeline.ExecuteAsync(
            async ct => await _redis.RemoveAsync(key, ct).WaitAsync(ct), token);

    public byte[]? Get(string key) => _redis.Get(key);

    public void Set(string key, byte[] value, DistributedCacheEntryOptions options) =>
        _redis.Set(key, value, options);

    public void Refresh(string key) => _redis.Refresh(key);

    public void Remove(string key) => _redis.Remove(key);
}
