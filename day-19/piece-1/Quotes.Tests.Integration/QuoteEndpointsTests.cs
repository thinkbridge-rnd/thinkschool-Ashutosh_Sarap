using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using QuotesApi.Data;
using QuotesApi.Messaging;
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

    private sealed class FakePublisher(Exception? failure = null) : IQuoteEventPublisher
    {
        public List<QuoteCreatedEvent> Events { get; } = [];

        public Task PublishAsync(QuoteCreatedEvent quoteEvent, CancellationToken cancellationToken)
        {
            Events.Add(quoteEvent);
            return failure is null ? Task.CompletedTask : Task.FromException(failure);
        }
    }

    private static WebApplicationFactory<Program> WithPublisher(
        QuotesWebApplicationFactory factory, IQuoteEventPublisher publisher) =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IQuoteEventPublisher>();
            services.AddSingleton(publisher);
        }));

    [Fact]
    public async Task CreateQuote_PublishesOneQuoteCreatedEvent()
    {
        using var factory = new QuotesWebApplicationFactory(sqlServer.ConnectionString);
        var publisher = new FakePublisher();
        using var app = WithPublisher(factory, publisher);
        using var client = app.CreateClient();

        var response = await client.SendAsync(Request(
            HttpMethod.Post, "/api/quotes", factory.CreateInternalToken("alice"), new { author = "Ada", text = "Hello." }));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = await response.Content.ReadFromJsonAsync<QuoteResponse>();
        var quoteEvent = Assert.Single(publisher.Events);
        Assert.NotEqual(Guid.Empty, quoteEvent.MessageId);
        Assert.Equal(created!.Id, quoteEvent.QuoteId);
        Assert.Equal("Ada", quoteEvent.Author);
        Assert.Equal(factory.Clock.UtcNow, quoteEvent.CreatedAt);
    }

    //The dual-write gap: the quote is kept and the client still gets its 201, but the event is lost
    [Fact]
    public async Task CreateQuote_PublishingFails_StillReturns201AndKeepsTheQuote()
    {
        using var factory = new QuotesWebApplicationFactory(sqlServer.ConnectionString);
        using var app = WithPublisher(factory, new FakePublisher(new InvalidOperationException("Service Bus is down.")));
        using var client = app.CreateClient();

        var response = await client.SendAsync(Request(
            HttpMethod.Post, "/api/quotes", factory.CreateInternalToken("alice"), new { author = "Ada", text = "Hello." }));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using var scope = app.Services.CreateScope();
        Assert.Equal(1, await scope.ServiceProvider.GetRequiredService<AppDbContext>().Quotes.CountAsync());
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
