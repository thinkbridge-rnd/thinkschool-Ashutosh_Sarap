using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using QuotesApi.Models;

namespace QuotesApi.Tests.Api;

//Collections are owned by the user who created them. The owner comes from the access token,
//and only the owner (with the write scope) may change the collection.
[Collection(SqlServerCollection.Name)]
public sealed class CollectionAuthorizationTests : IClassFixture<QuotesApiFactory>
{
    private readonly QuotesApiFactory _factory;
    private readonly HttpClient _client;

    public CollectionAuthorizationTests(QuotesApiFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    private string Token(string userId, bool withWriteScope = true) =>
        _factory.CreateAccessToken(userId, withWriteScope);

    private Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, string? token, object? body = null) =>
        _client.SendAsync(new HttpRequestMessage(method, url)
        {
            Content = body is null ? null : JsonContent.Create(body),
            Headers = { Authorization = token is null ? null : new AuthenticationHeaderValue("Bearer", token) }
        });

    private async Task<CollectionResponse> CreateCollectionAsync(string ownerUserId)
    {
        var response = await SendAsync(HttpMethod.Post, "/api/collections", Token(ownerUserId), new { name = "Favourites" });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CollectionResponse>())!;
    }

    private async Task<int> CreateQuoteAsync()
    {
        var response = await SendAsync(HttpMethod.Post, "/api/quotes", Token("quote-author"), new { author = "A", text = "B" });
        return (await response.Content.ReadFromJsonAsync<QuoteResponse>())!.Id;
    }

    private async Task<CollectionResponse> GetCollectionAsync(int id) =>
        (await _client.GetFromJsonAsync<CollectionResponse>($"/api/collections/{id}"))!;

    [Fact]
    public async Task CreateCollection_Anonymous_Returns401()
    {
        var response = await SendAsync(HttpMethod.Post, "/api/collections", token: null, new { name = "Favourites" });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task CreateCollection_WithoutWriteScope_Returns403()
    {
        var response = await SendAsync(
            HttpMethod.Post, "/api/collections", Token("alice", withWriteScope: false), new { name = "Favourites" });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task CreateCollection_OwnerIdInBody_IsIgnored_OwnerComesFromToken()
    {
        //Alice tries to create a collection in Bob's name
        var response = await SendAsync(
            HttpMethod.Post, "/api/collections", Token("alice"), new { name = "Favourites", ownerId = "bob" });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = (await response.Content.ReadFromJsonAsync<CollectionResponse>())!;
        Assert.Equal("alice", body.OwnerId);
    }

    [Fact]
    public async Task AddItem_ByOwner_ReturnsOk()
    {
        var collection = await CreateCollectionAsync("alice");
        var quoteId = await CreateQuoteAsync();

        var response = await SendAsync(
            HttpMethod.Post, $"/api/collections/{collection.Id}/items", Token("alice"), new { quoteId });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task AddItem_Anonymous_Returns401()
    {
        var collection = await CreateCollectionAsync("alice");
        var quoteId = await CreateQuoteAsync();

        var response = await SendAsync(
            HttpMethod.Post, $"/api/collections/{collection.Id}/items", token: null, new { quoteId });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task AddItem_ByAnotherUser_Returns403AndLeavesCollectionUnchanged()
    {
        var collection = await CreateCollectionAsync("alice");
        var quoteId = await CreateQuoteAsync();

        var response = await SendAsync(
            HttpMethod.Post, $"/api/collections/{collection.Id}/items", Token("bob"), new { quoteId });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Empty((await GetCollectionAsync(collection.Id)).Items);
    }

    [Fact]
    public async Task AddItem_ByOwnerWithoutWriteScope_Returns403()
    {
        var collection = await CreateCollectionAsync("alice");
        var quoteId = await CreateQuoteAsync();

        var response = await SendAsync(
            HttpMethod.Post,
            $"/api/collections/{collection.Id}/items",
            Token("alice", withWriteScope: false),
            new { quoteId });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task RemoveItem_ByAnotherUser_Returns403AndKeepsItem()
    {
        var collection = await CreateCollectionAsync("alice");
        var quoteId = await CreateQuoteAsync();
        await SendAsync(HttpMethod.Post, $"/api/collections/{collection.Id}/items", Token("alice"), new { quoteId });

        var response = await SendAsync(
            HttpMethod.Delete, $"/api/collections/{collection.Id}/items/{quoteId}", Token("bob"));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Single((await GetCollectionAsync(collection.Id)).Items);
    }

    [Fact]
    public async Task RemoveItem_ByOwner_ReturnsNoContent()
    {
        var collection = await CreateCollectionAsync("alice");
        var quoteId = await CreateQuoteAsync();
        await SendAsync(HttpMethod.Post, $"/api/collections/{collection.Id}/items", Token("alice"), new { quoteId });

        var response = await SendAsync(
            HttpMethod.Delete, $"/api/collections/{collection.Id}/items/{quoteId}", Token("alice"));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }
}
