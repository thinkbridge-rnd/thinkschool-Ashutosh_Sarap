using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using MediatR;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using QuotesApi.Data;
using QuotesApi.Models;
using QuotesApi.QuotesCommandQueries.Queries;

namespace Quotes.Tests.Integration;

//HybridCache on GET /api/quotes. The "Testing" environment has no Redis, so this is the in-memory level only.
[Collection(SqlServerCollection.Name)]
public class QuoteCacheTests(SqlServerContainerFixture sqlServer)
{
    private const string Url = "/api/quotes?page=1&size=10";

    [Fact]
    public async Task GetQuotes_AfterCreateAndDelete_ReturnsFreshData()
    {
        using var factory = new QuotesWebApplicationFactory(sqlServer.ConnectionString);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", factory.CreateInternalToken("alice"));
        Assert.Equal(0, (await GetPageAsync(client)).TotalCount);

        var created = await client.PostAsJsonAsync("/api/quotes", new { author = "Ada", text = "Hello." });

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal("Ada", Assert.Single((await GetPageAsync(client)).Items).Author);

        var deleted = await client.DeleteAsync(created.Headers.Location);

        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.Empty((await GetPageAsync(client)).Items);
    }

    [Fact]
    public async Task GetQuotes_ConcurrentRequestsForAColdKey_QueryTheDatabaseOnce()
    {
        var gate = new QueryGate();
        using var factory = new QuotesWebApplicationFactory(sqlServer.ConnectionString);
        using var gatedFactory = WithGate(factory, gate);
        using var client = gatedFactory.CreateClient();

        var requests = Enumerable.Range(0, 50).Select(_ => GetPageAsync(client)).ToList();
        await gate.Started.Task.WaitAsync(TimeSpan.FromSeconds(30));
        gate.Release.SetResult();
        await Task.WhenAll(requests);

        Assert.Equal(1, gate.Executions);
    }

    //The first request starts the query, but its scope is gone before the query runs
    [Fact]
    public async Task GetQuotes_FirstCallerDisconnects_OtherCallersStillGetTheResult()
    {
        var gate = new QueryGate();
        using var factory = new QuotesWebApplicationFactory(sqlServer.ConnectionString);
        using var gatedFactory = WithGate(factory, gate);
        using var client = gatedFactory.CreateClient();
        using var disconnect = new CancellationTokenSource();

        var first = client.GetAsync(Url, disconnect.Token);
        await gate.Started.Task.WaitAsync(TimeSpan.FromSeconds(30));
        var second = GetPageAsync(client);
        //No signal exists for "the second request joined", nor for "the first request's scope is disposed"
        await Task.Delay(500);
        await disconnect.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        await Task.Delay(500);
        gate.Release.SetResult();

        Assert.Equal(0, (await second).TotalCount);
        Assert.Equal(1, gate.Executions);
    }

    private static async Task<PagedQuotesResponse> GetPageAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<PagedQuotesResponse>(Url))!;

    private static WebApplicationFactory<Program> WithGate(QuotesWebApplicationFactory factory, QueryGate gate) =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddSingleton(gate);
            services.AddTransient<IRequestHandler<GetQuotesQuery, PagedQuotesResponse>, GatedGetQuotesHandler>();
        }));

    private sealed class QueryGate
    {
        public int Executions;

        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    //The real handler, held back until the test releases it
    private sealed class GatedGetQuotesHandler(AppDbContext dbContext, QueryGate gate)
        : IRequestHandler<GetQuotesQuery, PagedQuotesResponse>
    {
        public async Task<PagedQuotesResponse> Handle(GetQuotesQuery query, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref gate.Executions);
            gate.Started.TrySetResult();
            await gate.Release.Task.WaitAsync(cancellationToken);
            return await new GetQuotesHandler(dbContext).Handle(query, cancellationToken);
        }
    }
}
