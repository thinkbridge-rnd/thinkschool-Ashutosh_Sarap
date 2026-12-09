using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.IdentityModel.Tokens.Jwt;
using Microsoft.IdentityModel.Tokens;
using QuotesApi.Models;

namespace QuotesApi.Tests.Api;

public sealed class QuoteAuthorizationTests : IClassFixture<QuotesApiFactory>
{
    private readonly QuotesApiFactory _factory;
    private readonly HttpClient _client;

    public QuoteAuthorizationTests(QuotesApiFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    private Task<HttpResponseMessage> CreateQuoteAsync(string? token) =>
        _client.SendAsync(new HttpRequestMessage(HttpMethod.Post, "/api/quotes")
        {
            Content = JsonContent.Create(new { author = "Ada", text = "Hello" }),
            Headers = { Authorization = token is null ? null : new AuthenticationHeaderValue("Bearer", token) }
        });

    private Task<HttpResponseMessage> DeleteQuoteAsync(int id, string token) =>
        _client.SendAsync(new HttpRequestMessage(HttpMethod.Delete, $"/api/quotes/{id}")
        {
            Headers = { Authorization = new AuthenticationHeaderValue("Bearer", token) }
        });

    private async Task<int> CreateQuoteOwnedByAsync(string userId)
    {
        var response = await CreateQuoteAsync(_factory.CreateAccessToken(userId, withWriteScope: true));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<QuoteResponse>())!.Id;
    }

    // ---- Claim-based policy: can-edit-quotes ----

    [Fact]
    public async Task CreateQuote_WithWriteScope_ReturnsCreated()
    {
        var response = await CreateQuoteAsync(_factory.CreateAccessToken("alice", withWriteScope: true));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task CreateQuote_WithoutWriteScope_Returns403()
    {
        var response = await CreateQuoteAsync(_factory.CreateAccessToken("alice", withWriteScope: false));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task CreateQuote_WithoutToken_Returns401()
    {
        var response = await CreateQuoteAsync(token: null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task CreateQuote_WithTokenSignedByAnotherKey_Returns401()
    {
        //Has the right claim, but the signature cannot be verified, so authentication fails first
        var foreignKey = new SymmetricSecurityKey(RandomNumberGenerator.GetBytes(32));
        var handler = new JwtSecurityTokenHandler();
        var token = handler.WriteToken(handler.CreateToken(new SecurityTokenDescriptor
        {
            Claims = new Dictionary<string, object> { ["sub"] = "alice", ["scope"] = "quotes.write" },
            Expires = DateTime.UtcNow.AddMinutes(5),
            SigningCredentials = new SigningCredentials(foreignKey, SecurityAlgorithms.HmacSha256)
        }));

        var response = await CreateQuoteAsync(token);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // ---- Custom requirement: can-delete-own-quote ----

    [Fact]
    public async Task DeleteQuote_ByOwner_ReturnsNoContent()
    {
        var quoteId = await CreateQuoteOwnedByAsync("alice");

        var response = await DeleteQuoteAsync(quoteId, _factory.CreateAccessToken("alice", withWriteScope: false));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    [Fact]
    public async Task DeleteQuote_ByAnotherUser_Returns403AndKeepsQuote()
    {
        var quoteId = await CreateQuoteOwnedByAsync("alice");

        var response = await DeleteQuoteAsync(quoteId, _factory.CreateAccessToken("bob", withWriteScope: true));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);

        //The owner can still delete it, proving bob's request did not remove it
        var ownerDelete = await DeleteQuoteAsync(quoteId, _factory.CreateAccessToken("alice", withWriteScope: false));
        Assert.Equal(HttpStatusCode.NoContent, ownerDelete.StatusCode);
    }
}
