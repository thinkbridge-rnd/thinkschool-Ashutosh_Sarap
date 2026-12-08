using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using QuotesApi.Data;
using QuotesApi.Models;

namespace QuotesApi.Tests.Api;

public sealed class AuthTests : IClassFixture<QuotesApiFactory>
{
    private const string Email = "auth-user@example.com";
    private const string Password = "Hello123";

    private readonly QuotesApiFactory _factory;
    private readonly HttpClient _client;

    public AuthTests(QuotesApiFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
        SeedUser();
    }

    //Stores only the BCrypt hash, exactly as a real user row would
    private void SeedUser()
    {
        using var scope = _factory.Services.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        if (dbContext.Users.Any(u => u.Email == Email))
        {
            return;
        }

        dbContext.Users.Add(new User
        {
            Email = Email,
            PasswordHash = BCrypt.Net.BCrypt.HashPassword(Password)
        });
        dbContext.SaveChanges();
    }

    private static HttpRequestMessage CreateQuoteRequest(string? token) =>
        new(HttpMethod.Post, "/api/quotes")
        {
            Content = JsonContent.Create(new { author = "Ada", text = "Hello" }),
            Headers =
            {
                Authorization = token is null
                    ? null
                    : new AuthenticationHeaderValue("Bearer", token)
            }
        };

    [Fact]
    public async Task CreateQuote_WithoutToken_Returns401()
    {
        var response = await _client.SendAsync(CreateQuoteRequest(token: null));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task CreateQuote_WithTokenFromLogin_ReturnsCreated()
    {
        var login = await _client.PostAsJsonAsync(
            "/api/auth/login",
            new { email = Email, password = Password });
        var body = await login.Content.ReadFromJsonAsync<LoginResponse>();

        var response = await _client.SendAsync(CreateQuoteRequest(body!.AccessToken));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task CreateQuote_WithExpiredToken_Returns401WithExpiredChallenge()
    {
        //Issued an hour ago with a 15-minute lifetime, so it expired 45 minutes ago
        var expiredToken = _factory.CreateAccessToken(DateTimeOffset.UtcNow.AddHours(-1));

        var response = await _client.SendAsync(CreateQuoteRequest(expiredToken));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        var challenge = Assert.Single(response.Headers.WwwAuthenticate);
        Assert.Equal("Bearer", challenge.Scheme);
        Assert.Contains("error=\"invalid_token\"", challenge.Parameter);
        Assert.Contains("expired", challenge.Parameter);
    }

    [Fact]
    public async Task GetQuotes_WithoutToken_ReturnsOk()
    {
        var response = await _client.GetAsync("/api/quotes");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Login_WithCorrectCredentials_ReturnsTokens()
    {
        var response = await _client.PostAsJsonAsync(
            "/api/auth/login",
            new { email = Email, password = Password });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = json.RootElement;
        Assert.False(string.IsNullOrEmpty(root.GetProperty("access_token").GetString()));
        Assert.False(string.IsNullOrEmpty(root.GetProperty("refresh_token").GetString()));
        Assert.Equal(900, root.GetProperty("expires_in").GetInt32());
    }

    [Theory]
    [InlineData(Email, "WrongPassword")]
    [InlineData("nobody@example.com", Password)]
    public async Task Login_WithWrongCredentials_Returns401(string email, string password)
    {
        var response = await _client.PostAsJsonAsync(
            "/api/auth/login",
            new { email, password });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
