using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MediatR;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using QuotesApi.Data;
using QuotesApi.Models;
using QuotesApi.QuotesCommandQueries.Queries;

namespace Quotes.Tests.Integration;

//Characterization tests: they pin the JSON the Angular app (quotes-dashboard) depends on.
//They read the raw JSON on purpose. Deserializing into the C# DTOs ignores case and follows
//C# renames, so it would stay green when a property name changes on the wire.
[Collection(SqlServerCollection.Name)]
public class ApiContractTests(SqlServerContainerFixture sqlServer)
{
    private static async Task SeedAsync(QuotesWebApplicationFactory factory, params object[] entities)
    {
        using var scope = factory.Services.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        dbContext.AddRange(entities);
        await dbContext.SaveChangesAsync();
    }

    private static object[] Quotes(int count) =>
        [.. Enumerable.Range(1, count).Select(n => Quote.Create($"Author {n}", $"Text {n}", "owner-1"))];

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>();

    private static string[] PropertyNames(JsonElement element) =>
        [.. element.EnumerateObject().Select(property => property.Name)];

    [Fact]
    public async Task GetQuotes_Returns200WithPagedObjectAndExactPropertyNames()
    {
        using var factory = new QuotesWebApplicationFactory(sqlServer.ConnectionString);
        using var client = factory.CreateClient();
        await SeedAsync(factory, Quotes(3));

        var response = await client.GetAsync("/api/quotes?page=2&size=2");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        var body = await ReadJsonAsync(response);
        Assert.Equal(JsonValueKind.Object, body.ValueKind); //not a bare array
        Assert.Equal(["items", "page", "size", "totalCount"], PropertyNames(body));
        Assert.Equal(2, body.GetProperty("page").GetInt32());
        Assert.Equal(2, body.GetProperty("size").GetInt32());
        Assert.Equal(3, body.GetProperty("totalCount").GetInt32()); //all quotes, not just this page

        var item = Assert.Single(body.GetProperty("items").EnumerateArray());
        Assert.Equal(["id", "author", "text"], PropertyNames(item));
        Assert.Equal(JsonValueKind.Number, item.GetProperty("id").ValueKind);
        Assert.Equal("Author 3", item.GetProperty("author").GetString());
        Assert.Equal("Text 3", item.GetProperty("text").GetString());
    }

    [Theory]
    [InlineData("/api/quotes", 1, 10, 10)]
    [InlineData("/api/quotes?page=2", 2, 10, 2)]
    [InlineData("/api/quotes?page=1&size=20", 1, 20, 12)]
    public async Task GetQuotes_AppliesDefaultAndExplicitPagination(string url, int page, int size, int itemCount)
    {
        using var factory = new QuotesWebApplicationFactory(sqlServer.ConnectionString);
        using var client = factory.CreateClient();
        await SeedAsync(factory, Quotes(12));

        var body = await ReadJsonAsync(await client.GetAsync(url));

        Assert.Equal(page, body.GetProperty("page").GetInt32());
        Assert.Equal(size, body.GetProperty("size").GetInt32());
        Assert.Equal(12, body.GetProperty("totalCount").GetInt32());
        Assert.Equal(itemCount, body.GetProperty("items").GetArrayLength());
    }

    [Fact]
    public async Task GetQuotes_NoQuotes_Returns200WithEmptyItemsArray()
    {
        using var factory = new QuotesWebApplicationFactory(sqlServer.ConnectionString);
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/api/quotes");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ReadJsonAsync(response);
        Assert.Equal(JsonValueKind.Array, body.GetProperty("items").ValueKind);
        Assert.Equal(0, body.GetProperty("items").GetArrayLength());
        Assert.Equal(0, body.GetProperty("totalCount").GetInt32());
    }

    //The last case is the first page whose offset no longer fits in an Int32
    [Theory]
    [InlineData("page=0&size=10", "page", "Page must be greater than zero.")]
    [InlineData("page=1&size=0", "size", "Size must be between 1 and 100.")]
    [InlineData("page=1&size=101", "size", "Size must be between 1 and 100.")]
    [InlineData("page=21474838&size=100", "page", "The requested page offset is too large.")]
    public async Task GetQuotes_InvalidPagination_Returns400ValidationProblemJson(
        string query, string field, string message)
    {
        using var factory = new QuotesWebApplicationFactory(sqlServer.ConnectionString);
        using var client = factory.CreateClient();

        var response = await client.GetAsync($"/api/quotes?{query}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var body = await ReadJsonAsync(response);
        Assert.Equal(400, body.GetProperty("status").GetInt32());
        Assert.Equal("One or more validation errors occurred.", body.GetProperty("title").GetString());
        Assert.False(body.TryGetProperty("detail", out _));

        //errors: field name -> array of messages, and only the invalid field
        var error = Assert.Single(body.GetProperty("errors").EnumerateObject());
        Assert.Equal(field, error.Name);
        Assert.Equal([message], error.Value.EnumerateArray().Select(m => m.GetString()));
    }

    //A 400 is not always a ProblemDetails: a value that cannot be bound has no body at all
    [Fact]
    public async Task GetQuotes_NonNumericPage_Returns400WithEmptyBody()
    {
        using var factory = new QuotesWebApplicationFactory(sqlServer.ConnectionString);
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/api/quotes?page=abc");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task UnhandledException_Returns500ProblemDetailsWithoutExceptionText()
    {
        using var factory = new QuotesWebApplicationFactory(sqlServer.ConnectionString);
        using var failing = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddTransient<IRequestHandler<GetQuotesQuery, PagedQuotesResponse>, ThrowingHandler>()));
        using var client = failing.CreateClient();

        var response = await client.GetAsync("/api/quotes?page=1&size=10");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        //Not application/problem+json: WriteAsJsonAsync replaces the type GlobalExceptionHandler sets.
        //So a client must recognise ProblemDetails by its shape, not by the Content-Type.
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        Assert.DoesNotContain(ThrowingHandler.Secret, await response.Content.ReadAsStringAsync());
        var body = await ReadJsonAsync(response);
        Assert.Equal("An unexpected error occurred.", body.GetProperty("title").GetString());
        Assert.Equal(500, body.GetProperty("status").GetInt32());
        Assert.Equal(
            "An unexpected error occurred while processing your request.",
            body.GetProperty("detail").GetString());
        Assert.Equal("/api/quotes", body.GetProperty("instance").GetString());
    }

    [Fact]
    public async Task Login_ReturnsSnakeCaseTokenFields_AndWrongPasswordReturns401WithEmptyBody()
    {
        using var factory = new QuotesWebApplicationFactory(sqlServer.ConnectionString);
        using var client = factory.CreateClient();
        await SeedAsync(factory, new User
        {
            Email = "contract@example.com",
            PasswordHash = BCrypt.Net.BCrypt.HashPassword("Correct-Horse-1")
        });

        var ok = await client.PostAsJsonAsync(
            "/api/auth/login", new { email = "contract@example.com", password = "Correct-Horse-1" });
        var wrong = await client.PostAsJsonAsync(
            "/api/auth/login", new { email = "contract@example.com", password = "wrong" });

        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var body = await ReadJsonAsync(ok);
        Assert.Equal(
            ["access_token", "refresh_token", "expires_in", "refresh_token_expires_in"],
            PropertyNames(body));
        //Assert.False, not NotEmpty: a failing NotEmpty/Equal could print the token
        Assert.False(string.IsNullOrEmpty(body.GetProperty("access_token").GetString()));
        Assert.False(string.IsNullOrEmpty(body.GetProperty("refresh_token").GetString()));
        Assert.Equal(900, body.GetProperty("expires_in").GetInt32());
        Assert.Equal(604800, body.GetProperty("refresh_token_expires_in").GetInt32());

        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        Assert.Empty(await wrong.Content.ReadAsStringAsync());
    }

    private sealed class ThrowingHandler : IRequestHandler<GetQuotesQuery, PagedQuotesResponse>
    {
        public const string Secret = "internal-exception-text";

        public Task<PagedQuotesResponse> Handle(GetQuotesQuery query, CancellationToken cancellationToken) =>
            throw new InvalidOperationException(Secret);
    }
}
