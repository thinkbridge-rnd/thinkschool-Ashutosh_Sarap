using System.Data.Common;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Tokens;
using QuotesApi.Auth;
using QuotesApi.Data;
using QuotesApi.Models;
using QuotesApi.Tests.Fakes;

namespace QuotesApi.Tests.Api;

//Runs the real app against an isolated in-memory SQLite database
public sealed class QuotesApiFactory : WebApplicationFactory<Program>
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private readonly CollectionWriteCancellationInterceptor _writeInterceptor = new();

    internal CollectionWriteCancellationInterceptor WriteInterceptor => _writeInterceptor;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        _connection.Open();

        //A fresh random key per test run, so tests never depend on the developer's user secrets
        builder.UseSetting(
            "Jwt:Key",
            Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));

        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<DbContextOptions<AppDbContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
            services.AddDbContext<AppDbContext>(options =>
                options.UseSqlite(_connection).AddInterceptors(_writeInterceptor));
        });
    }

    //Signs a token with the app's key; pass a past time to get an already-expired token
    public string CreateAccessToken(DateTimeOffset? issuedAt = null)
    {
        var generator = new JwtTokenGenerator(
            Services.GetRequiredService<IConfiguration>(),
            new FakeClock(issuedAt ?? DateTimeOffset.UtcNow));

        return generator.CreateAccessToken(
            new User { Id = 1, Email = "test@example.com", PasswordHash = "unused" });
    }

    //Signs a token for any user id, with or without the quotes.write scope
    public string CreateAccessToken(string userId, bool withWriteScope)
    {
        var key = JwtTokenGenerator.CreateSigningKey(
            Services.GetRequiredService<IConfiguration>()["Jwt:Key"]!);

        List<Claim> claims = [new(JwtRegisteredClaimNames.Sub, userId)];
        if (withWriteScope)
        {
            claims.Add(new Claim("scope", "quotes.write"));
        }

        var handler = new JwtSecurityTokenHandler();
        return handler.WriteToken(handler.CreateToken(new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(claims),
            Expires = DateTime.UtcNow.AddMinutes(5),
            SigningCredentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256)
        }));
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        _connection.Dispose();
    }
}

internal sealed class CollectionWriteCancellationInterceptor : DbCommandInterceptor
{
    private static readonly TaskCompletionSource<bool> NeverReleased = new(
        TaskCreationOptions.RunContinuationsAsynchronously);

    private readonly TaskCompletionSource<CancellationToken> _writeStarted = new(
        TaskCreationOptions.RunContinuationsAsynchronously);
    private int _pauseNextWrite;
    private int _writeCancellationObserved;

    public Task<CancellationToken> WriteStarted => _writeStarted.Task;

    public bool WriteCancellationObserved =>
        Volatile.Read(ref _writeCancellationObserved) != 0;

    public void PauseNextWrite() => Interlocked.Exchange(ref _pauseNextWrite, 1);

    public void StopPausing() => Interlocked.Exchange(ref _pauseNextWrite, 0);

    public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default)
    {
        await PauseWriteUntilCanceledAsync(command, cancellationToken);
        return result;
    }

    private async ValueTask PauseWriteUntilCanceledAsync(
        DbCommand command,
        CancellationToken cancellationToken)
    {
        if (!command.CommandText.Contains(
                "INSERT INTO \"CollectionItems\"",
                StringComparison.OrdinalIgnoreCase) ||
            Interlocked.Exchange(ref _pauseNextWrite, 0) == 0)
        {
            return;
        }

        _writeStarted.TrySetResult(cancellationToken);
        try
        {
            await NeverReleased.Task.WaitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            Volatile.Write(ref _writeCancellationObserved, 1);
            throw;
        }
    }
}

public sealed class CollectionEndpointsTests : IClassFixture<QuotesApiFactory>
{
    private readonly HttpClient _client;
    private readonly QuotesApiFactory _factory;

    public CollectionEndpointsTests(QuotesApiFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
        //Creating and deleting quotes now requires a signed-in user
        _client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", factory.CreateAccessToken());
    }

    private async Task<CollectionResponse> CreateCollectionAsync(string name = "Favourites")
    {
        var response = await _client.PostAsJsonAsync(
            "/api/collections",
            new { name, ownerId = "owner-1" });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CollectionResponse>())!;
    }

    private async Task<int> CreateQuoteAsync()
    {
        var response = await _client.PostAsJsonAsync(
            "/api/quotes",
            new { author = "Someone", text = "Something wise." });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<QuoteResponse>())!.Id;
    }

    [Fact]
    public async Task CreateCollection_ReturnsCreatedWithLocation()
    {
        var response = await _client.PostAsJsonAsync(
            "/api/collections",
            new { name = "Morning reads", ownerId = "owner-1" });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = (await response.Content.ReadFromJsonAsync<CollectionResponse>())!;
        Assert.Equal("Morning reads", body.Name);
        Assert.Empty(body.Items);
        Assert.Equal($"/api/collections/{body.Id}", response.Headers.Location?.ToString());
    }

    [Fact]
    public async Task CreateCollection_WithInvalidName_ReturnsBadRequestProblem()
    {
        var response = await _client.PostAsJsonAsync(
            "/api/collections",
            new { name = "ab", ownerId = "owner-1" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.Contains("between 3 and 80", problem!.Detail);
    }

    [Fact]
    public async Task AddAndRemoveItem_RoundTripsThroughDatabase()
    {
        var collection = await CreateCollectionAsync();
        var quoteId = await CreateQuoteAsync();

        var add = await _client.PostAsJsonAsync(
            $"/api/collections/{collection.Id}/items",
            new { quoteId });
        Assert.Equal(HttpStatusCode.OK, add.StatusCode);

        var afterAdd = await _client.GetFromJsonAsync<CollectionResponse>(
            $"/api/collections/{collection.Id}");
        Assert.Equal(quoteId, Assert.Single(afterAdd!.Items).QuoteId);

        var remove = await _client.DeleteAsync(
            $"/api/collections/{collection.Id}/items/{quoteId}");
        Assert.Equal(HttpStatusCode.NoContent, remove.StatusCode);

        var afterRemove = await _client.GetFromJsonAsync<CollectionResponse>(
            $"/api/collections/{collection.Id}");
        Assert.Empty(afterRemove!.Items);
    }

    [Fact]
    public async Task AddItem_Duplicate_ReturnsBadRequest()
    {
        var collection = await CreateCollectionAsync();
        var quoteId = await CreateQuoteAsync();
        var url = $"/api/collections/{collection.Id}/items";

        await _client.PostAsJsonAsync(url, new { quoteId });
        var duplicate = await _client.PostAsJsonAsync(url, new { quoteId });

        Assert.Equal(HttpStatusCode.BadRequest, duplicate.StatusCode);
    }

    [Fact]
    public async Task AddItem_UnknownQuote_ReturnsNotFound()
    {
        var collection = await CreateCollectionAsync();

        var response = await _client.PostAsJsonAsync(
            $"/api/collections/{collection.Id}/items",
            new { quoteId = 999_999 });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task AddItem_UnknownCollection_ReturnsNotFound()
    {
        var quoteId = await CreateQuoteAsync();

        var response = await _client.PostAsJsonAsync(
            "/api/collections/999999/items",
            new { quoteId });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task AddItem_WhenRequestIsCanceledDuringDatabaseWrite_DoesNotPersistItem()
    {
        var collection = await CreateCollectionAsync();
        var quoteId = await CreateQuoteAsync();
        var writeInterceptor = _factory.WriteInterceptor;
        writeInterceptor.PauseNextWrite();
        using var cancellation = new CancellationTokenSource();
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"/api/collections/{collection.Id}/items")
        {
            Content = JsonContent.Create(new { quoteId })
        };

        Task<HttpResponseMessage>? requestTask = null;
        HttpResponseMessage? response = null;

        try
        {
            requestTask = _client.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                cancellation.Token);

            var databaseToken = await writeInterceptor.WriteStarted.WaitAsync(
                TimeSpan.FromSeconds(10));

            cancellation.Cancel();

            Assert.True(databaseToken.CanBeCanceled);
            Assert.True(databaseToken.IsCancellationRequested);

            var requestException = await Record.ExceptionAsync(async () =>
                response = await requestTask.WaitAsync(TimeSpan.FromSeconds(10)));

            Assert.True(
                requestException is null or OperationCanceledException or HttpRequestException or IOException,
                $"Unexpected request failure: {requestException}");
            Assert.True(writeInterceptor.WriteCancellationObserved);
            Assert.True(response is null || !response.IsSuccessStatusCode);

            var afterCancellation = await _client.GetFromJsonAsync<CollectionResponse>(
                $"/api/collections/{collection.Id}");
            Assert.Empty(afterCancellation!.Items);
        }
        finally
        {
            cancellation.Cancel();
            writeInterceptor.StopPausing();

            if (requestTask is not null)
            {
                try
                {
                    response ??= await requestTask;
                }
                catch (OperationCanceledException)
                {
                }
                catch (HttpRequestException)
                {
                }
                catch (IOException)
                {
                }
            }

            response?.Dispose();
        }
    }

    [Fact]
    public async Task RemoveItem_NotInCollection_ReturnsNotFound()
    {
        var collection = await CreateCollectionAsync();

        var response = await _client.DeleteAsync(
            $"/api/collections/{collection.Id}/items/12345");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task ExistingQuoteEndpoints_StillWork()
    {
        var quoteId = await CreateQuoteAsync();

        var get = await _client.GetAsync($"/api/quotes/{quoteId}");
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);

        var page = await _client.GetAsync("/api/quotes?page=1&size=10");
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);

        var delete = await _client.DeleteAsync($"/api/quotes/{quoteId}");
        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
    }
}
