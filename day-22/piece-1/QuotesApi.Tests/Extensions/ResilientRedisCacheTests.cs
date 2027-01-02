using Microsoft.Extensions.Caching.Distributed;
using Polly.CircuitBreaker;
using QuotesApi.Extensions;
using QuotesApi.Tests.Fakes;
using StackExchange.Redis;
using Xunit.Abstractions;

namespace QuotesApi.Tests.Extensions;

//The real Polly pipeline with its real timings. Only Redis is faked, so no Docker is needed.
public sealed class ResilientRedisCacheTests(ITestOutputHelper output)
{
    [Fact]
    public async Task Circuit_opens_under_sustained_failure_and_recovers()
    {
        var redis = new FakeRedis { IsDown = true };
        var logger = new ListLogger<ResilientRedisCache>();
        var cache = new ResilientRedisCache(redis, logger);

        //First call: 1 attempt + 2 retries = 3 failures, one short of the breaker's minimum of 4
        await Assert.ThrowsAsync<RedisException>(() => cache.GetAsync("key"));
        Assert.Equal(3, redis.Calls);
        Assert.Empty(logger.Entries);

        //The 4th failure opens the circuit, so this call's retry is already rejected
        await Assert.ThrowsAsync<BrokenCircuitException>(() => cache.GetAsync("key"));
        Assert.Equal(4, redis.Calls);
        Assert.Equal(["Redis circuit OPENED"], Messages());

        //While open, nothing reaches Redis, even though it is healthy again
        redis.IsDown = false;
        for (var i = 0; i < 5; i++)
        {
            await Assert.ThrowsAsync<BrokenCircuitException>(() => cache.GetAsync("key"));
        }
        Assert.Equal(4, redis.Calls);

        //After the 10-second break one successful trial call closes the circuit
        await Task.Delay(TimeSpan.FromSeconds(10.5));
        Assert.Equal(FakeRedis.Value, await cache.GetAsync("key"));
        Assert.Equal(5, redis.Calls);
        Assert.Equal(["Redis circuit OPENED", "Redis circuit HALF-OPEN", "Redis circuit CLOSED"], Messages());

        logger.Entries.ForEach(e => output.WriteLine($"[{e.Level}] {e.Message}"));

        IEnumerable<string> Messages() => logger.Entries.Select(e => e.Message);
    }

    private sealed class FakeRedis : IDistributedCache
    {
        public static readonly byte[] Value = [1, 2, 3];

        public bool IsDown { get; set; }

        public int Calls { get; private set; }

        public Task<byte[]?> GetAsync(string key, CancellationToken token = default)
        {
            Calls++;
            return IsDown
                ? Task.FromException<byte[]?>(new RedisException("Redis is down"))
                : Task.FromResult<byte[]?>(Value);
        }

        //Not used by the test
        public byte[]? Get(string key) => throw new NotSupportedException();
        public void Set(string key, byte[] value, DistributedCacheEntryOptions options) => throw new NotSupportedException();
        public Task SetAsync(string key, byte[] value, DistributedCacheEntryOptions options, CancellationToken token = default) => throw new NotSupportedException();
        public void Refresh(string key) => throw new NotSupportedException();
        public Task RefreshAsync(string key, CancellationToken token = default) => throw new NotSupportedException();
        public void Remove(string key) => throw new NotSupportedException();
        public Task RemoveAsync(string key, CancellationToken token = default) => throw new NotSupportedException();
    }
}
