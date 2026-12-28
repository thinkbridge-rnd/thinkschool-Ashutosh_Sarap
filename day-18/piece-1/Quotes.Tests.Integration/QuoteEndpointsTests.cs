using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using QuotesApi.BackgroundJobs;
using QuotesApi.Data;
using QuotesApi.Models;

namespace Quotes.Tests.Integration;

//Each test creates its own factory, so it gets its own app instance and its own empty database
[Collection(SqlServerCollection.Name)]
public class QuoteEndpointsTests(SqlServerContainerFixture sqlServer)
{
    private static async Task<int> SeedQuoteAsync(QuotesWebApplicationFactory factory, string author, string ownerId)
    {
        using var scope = factory.Services.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var quote = Quote.Create(author, $"A quote by {author}.", ownerId);
        dbContext.Quotes.Add(quote);
        await dbContext.SaveChangesAsync();
        return quote.Id;
    }

    private static HttpRequestMessage Request(HttpMethod method, string url, string? token, object? body = null) =>
        new(method, url)
        {
            Content = body is null ? null : JsonContent.Create(body),
            Headers = { Authorization = token is null ? null : new AuthenticationHeaderValue("Bearer", token) }
        };

    [Fact]
    public async Task GetQuotes_ValidPagination_ReturnsRequestedPage()
    {
        using var factory = new QuotesWebApplicationFactory(sqlServer.ConnectionString);
        using var client = factory.CreateClient();
        await SeedQuoteAsync(factory, "Ada", "owner-1");
        await SeedQuoteAsync(factory, "Grace", "owner-1");
        await SeedQuoteAsync(factory, "Linus", "owner-1");

        var response = await client.GetAsync("/api/quotes?page=1&size=2");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<PagedQuotesResponse>();
        Assert.NotNull(body);
        Assert.Equal(1, body.Page);
        Assert.Equal(2, body.Size);
        Assert.Equal(3, body.TotalCount);
        Assert.Equal(["Ada", "Grace"], body.Items.Select(q => q.Author));
    }

    [Fact]
    public async Task GetQuotes_InvalidPagination_Returns400ValidationProblem()
    {
        using var factory = new QuotesWebApplicationFactory(sqlServer.ConnectionString);
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/api/quotes?page=0&size=101");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<HttpValidationProblemDetails>();
        Assert.NotNull(problem);
        Assert.Equal(400, problem.Status);
        Assert.Equal(["Page must be greater than zero."], problem.Errors["page"]);
        Assert.Equal(["Size must be between 1 and 100."], problem.Errors["size"]);
    }

    //DEMONSTRATION TEST: happy path
    [Fact]
    public async Task CreateQuote_WithValidInternalJwt_Returns201AndPersistsQuote()
    {
        using var factory = new QuotesWebApplicationFactory(sqlServer.ConnectionString);
        using var client = factory.CreateClient();
        var token = factory.CreateInternalToken("alice");

        var response = await client.SendAsync(Request(
            HttpMethod.Post, "/api/quotes", token, new { author = "Ada Lovelace", text = "Imagination is the discovering faculty." }));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = await response.Content.ReadFromJsonAsync<QuoteResponse>();
        Assert.NotNull(created);
        Assert.Equal($"/api/quotes/{created.Id}", response.Headers.Location?.ToString());

        //Read it back straight from SQL Server with a fresh DbContext: it really was saved
        using var scope = factory.Services.CreateScope();
        var saved = await scope.ServiceProvider.GetRequiredService<AppDbContext>()
            .Quotes.AsNoTracking().SingleAsync(q => q.Id == created.Id);
        Assert.Equal("Ada Lovelace", saved.Author);
        Assert.Equal("Imagination is the discovering faculty.", saved.Content);
        Assert.Equal("alice", saved.OwnerId);
    }

    //Real queue and real worker: each job takes 10 seconds, so the responses cannot have waited for one
    [Fact]
    public async Task CreateQuote_SeveralRequests_EnqueueJobsWithoutWaitingForThem()
    {
        using var factory = new QuotesWebApplicationFactory(sqlServer.ConnectionString);
        using var client = factory.CreateClient();
        var token = factory.CreateInternalToken("alice");
        var queue = factory.Services.GetRequiredService<IQuoteJobQueue>();

        var stopwatch = Stopwatch.StartNew();
        for (var i = 1; i <= 3; i++)
        {
            var response = await client.SendAsync(Request(
                HttpMethod.Post, "/api/quotes", token, new { author = "Ada", text = $"Quote {i}" }));
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        }

        //Three jobs, one taken by the worker: two are left waiting
        while (queue.Count != 2 && stopwatch.Elapsed < TimeSpan.FromSeconds(9))
        {
            await Task.Delay(20);
        }

        Assert.Equal(2, queue.Count);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(9), $"Took {stopwatch.Elapsed}");

        using var scope = factory.Services.CreateScope();
        Assert.Equal(3, await scope.ServiceProvider.GetRequiredService<AppDbContext>().Quotes.CountAsync());
    }

    //DEMONSTRATION TEST: error path
    [Fact]
    public async Task CreateQuote_WithoutToken_Returns401AndSavesNothing()
    {
        using var factory = new QuotesWebApplicationFactory(sqlServer.ConnectionString);
        using var client = factory.CreateClient();

        var response = await client.SendAsync(Request(
            HttpMethod.Post, "/api/quotes", token: null, new { author = "Ada Lovelace", text = "No token." }));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("Bearer", Assert.Single(response.Headers.WwwAuthenticate).Scheme);

        using var scope = factory.Services.CreateScope();
        Assert.Equal(0, await scope.ServiceProvider.GetRequiredService<AppDbContext>().Quotes.CountAsync());
    }

    [Fact]
    public async Task GetQuoteById_WithEntraAccessToken_Returns200()
    {
        using var factory = new QuotesWebApplicationFactory(sqlServer.ConnectionString);
        using var client = factory.CreateClient();
        var id = await SeedQuoteAsync(factory, "Grace Hopper", "owner-1");

        var response = await client.SendAsync(Request(
            HttpMethod.Get, $"/api/quotes/{id}", factory.CreateEntraToken("entra-user", scp: "access_as_user")));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var quote = await response.Content.ReadFromJsonAsync<QuoteResponse>();
        Assert.Equal(new QuoteResponse(id, "Grace Hopper", "A quote by Grace Hopper."), quote);
    }

    [Fact]
    public async Task GetQuoteById_UnknownId_Returns404()
    {
        using var factory = new QuotesWebApplicationFactory(sqlServer.ConnectionString);
        using var client = factory.CreateClient();

        var response = await client.SendAsync(Request(
            HttpMethod.Get, "/api/quotes/999", factory.CreateEntraToken("entra-user", scp: "access_as_user")));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task DeleteQuote_ByOwner_Returns204AndSoftDeletesQuote()
    {
        using var factory = new QuotesWebApplicationFactory(sqlServer.ConnectionString);
        using var client = factory.CreateClient();
        var id = await SeedQuoteAsync(factory, "Ada", ownerId: "alice");

        var response = await client.SendAsync(Request(
            HttpMethod.Delete, $"/api/quotes/{id}", factory.CreateInternalToken("alice")));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        using var scope = factory.Services.CreateScope();
        var quote = await scope.ServiceProvider.GetRequiredService<AppDbContext>()
            .Quotes.IgnoreQueryFilters().AsNoTracking().SingleAsync(q => q.Id == id);
        Assert.True(quote.IsDeleted);
    }
}
