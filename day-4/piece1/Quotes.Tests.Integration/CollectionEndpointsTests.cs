using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using QuotesApi.Data;
using QuotesApi.Models;

namespace Quotes.Tests.Integration;

[Collection(SqlServerCollection.Name)]
public class CollectionEndpointsTests(SqlServerContainerFixture sqlServer)
{
    private static async Task<int> SeedQuoteAsync(QuotesWebApplicationFactory factory)
    {
        using var scope = factory.Services.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var quote = Quote.Create("Ada", "Some text.", "quote-author");
        dbContext.Quotes.Add(quote);
        await dbContext.SaveChangesAsync();
        return quote.Id;
    }

    private static HttpRequestMessage Request(HttpMethod method, string url, string token, object? body = null) =>
        new(method, url)
        {
            Content = body is null ? null : JsonContent.Create(body),
            Headers = { Authorization = new AuthenticationHeaderValue("Bearer", token) }
        };

    [Fact]
    public async Task CollectionLifecycle_CreateGetAddRemove_ReturnsExpectedStatusesAndData()
    {
        using var factory = new QuotesWebApplicationFactory(sqlServer.ConnectionString);
        using var client = factory.CreateClient();
        var alice = factory.CreateInternalToken("alice");
        var quoteId = await SeedQuoteAsync(factory);

        //Create: the owner comes from the token
        var create = await client.SendAsync(Request(HttpMethod.Post, "/api/collections", alice, new { name = "Favourites" }));
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        var collection = (await create.Content.ReadFromJsonAsync<CollectionResponse>())!;
        Assert.Equal("Favourites", collection.Name);
        Assert.Equal("alice", collection.OwnerId);
        Assert.Equal($"/api/collections/{collection.Id}", create.Headers.Location?.ToString());

        //Get
        var fetched = await client.GetFromJsonAsync<CollectionResponse>($"/api/collections/{collection.Id}");
        Assert.Empty(fetched!.Items);

        //Add: the item is stamped with the FakeClock time
        var add = await client.SendAsync(Request(
            HttpMethod.Post, $"/api/collections/{collection.Id}/items", alice, new { quoteId }));
        Assert.Equal(HttpStatusCode.OK, add.StatusCode);
        var item = Assert.Single((await add.Content.ReadFromJsonAsync<CollectionResponse>())!.Items);
        Assert.Equal(quoteId, item.QuoteId);
        Assert.Equal(factory.Clock.UtcNow.UtcDateTime, item.AddedAt);

        //Remove
        var remove = await client.SendAsync(Request(
            HttpMethod.Delete, $"/api/collections/{collection.Id}/items/{quoteId}", alice));
        Assert.Equal(HttpStatusCode.NoContent, remove.StatusCode);

        var afterRemove = await client.GetFromJsonAsync<CollectionResponse>($"/api/collections/{collection.Id}");
        Assert.Empty(afterRemove!.Items);
    }

    [Fact]
    public async Task AddItem_ToAnotherUsersCollection_Returns403AndLeavesCollectionUnchanged()
    {
        using var factory = new QuotesWebApplicationFactory(sqlServer.ConnectionString);
        using var client = factory.CreateClient();
        var quoteId = await SeedQuoteAsync(factory);
        var create = await client.SendAsync(Request(
            HttpMethod.Post, "/api/collections", factory.CreateInternalToken("alice"), new { name = "Alice's list" }));
        var collection = (await create.Content.ReadFromJsonAsync<CollectionResponse>())!;

        //Bob is signed in and has the write scope, but does not own the collection
        var response = await client.SendAsync(Request(
            HttpMethod.Post, $"/api/collections/{collection.Id}/items", factory.CreateInternalToken("bob"), new { quoteId }));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var unchanged = await client.GetFromJsonAsync<CollectionResponse>($"/api/collections/{collection.Id}");
        Assert.Empty(unchanged!.Items);
    }
}
