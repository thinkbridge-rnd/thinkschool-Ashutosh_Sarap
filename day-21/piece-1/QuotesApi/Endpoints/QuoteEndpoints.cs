using System.Security.Claims;
using MediatR;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Caching.Hybrid;
using QuotesApi.Auth;
using QuotesApi.Models;
using QuotesApi.QuotesCommandQueries.Commands;
using QuotesApi.QuotesCommandQueries.Queries;
using QuotesApi.Repositories;
using System.Threading;

namespace QuotesApi.Endpoints;

public static class QuoteEndpoints
{
    private const int MaxPageSize = 100;

    //On every cached page, so one call can invalidate all of them
    private const string QuotesCacheTag = "quotes";

    private static readonly HybridCacheEntryOptions QuotesCacheOptions = new()
    {
        Expiration = TimeSpan.FromMinutes(5),
        //Shorter, because invalidation does not reach the memory of other app instances
        LocalCacheExpiration = TimeSpan.FromMinutes(1)
    };

    public static WebApplication MapQuoteEndpoints(this WebApplication app)
    {
        var quoteGroup = app.MapGroup("/api/quotes");

        quoteGroup.MapGet("", GetQuotesAsync);
        quoteGroup.MapPost("", CreateAsync).RequireAuthorization("can-edit-quotes");
        quoteGroup.MapGet("/{id:int}", GetByIdAsync).RequireAuthorization();
        quoteGroup.MapDelete("/{id:int}", DeleteAsync).RequireAuthorization("can-delete-own-quote");

        return app;
    }

    private static async Task<Results<Ok<PagedQuotesResponse>, ValidationProblem>> GetQuotesAsync(
        HybridCache cache,
        IServiceScopeFactory scopeFactory,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken,
        int page = 1,
        int size = 10)
    {
        //ILogger<T> can't take a static class, so create the logger with this class's category
        var logger = loggerFactory.CreateLogger(typeof(QuoteEndpoints));
        // Thread.Sleep(1500); // Simulate a long-running operation for demonstration purposes
        logger.LogInformation(
            "Fetching quotes for page {Page} with size {Size}",
            page,
            size);

        var errors = new Dictionary<string, string[]>();
        var offset = ((long)page - 1) * size;

        if (page < 1)
        {
            errors["page"] = ["Page must be greater than zero."];
        }

        if (size < 1 || size > MaxPageSize)
        {
            errors["size"] = [$"Size must be between 1 and {MaxPageSize}."];
        }

        if (page > 0 && size > 0 && offset > int.MaxValue)
        {
            errors["page"] = ["The requested page offset is too large."];
        }

        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        //Concurrent requests for the same key share one run of this factory. It can outlive the request
        //that started it, so it needs its own scope (and DbContext) instead of the request's.
        var response = await cache.GetOrCreateAsync(
            $"quotes:page:{page}:size:{size}",
            async token =>
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var sender = scope.ServiceProvider.GetRequiredService<ISender>();
                return await sender.Send(new GetQuotesQuery(page, size), token);
            },
            QuotesCacheOptions,
            [QuotesCacheTag],
            cancellationToken);

        logger.LogInformation(
            "Retrieved {QuoteCount} quotes for page {Page} out of {TotalCount} in total",
            response.Items.Count,
            page,
            response.TotalCount);

        return TypedResults.Ok(response);
    }

    private static async Task<Created<QuoteResponse>> CreateAsync(
        CreateQuoteRequest request,
        ClaimsPrincipal user,
        ISender sender,
        HybridCache cache,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        //The request body is validated before this runs; domain rules run in the handler (Quote.Create)
        var command = new CreateQuoteCommand(
            request.Author,
            request.Text,
            user.GetUserId() ?? string.Empty);

        //Also saves the quote's event; OutboxRelay publishes it, so this request does not need Service Bus
        var createdQuote = await sender.Send(command, cancellationToken);
        await InvalidateQuotesCacheAsync(cache, loggerFactory);

        return TypedResults.Created(
            $"/api/quotes/{createdQuote.Id}",
            createdQuote);
    }

    private static async Task<Results<Ok<QuoteResponse>, NotFound>> GetByIdAsync(
        int id,
        IQuoteRepository quoteRepository,
        CancellationToken cancellationToken)
    {
        var quote = await quoteRepository.GetByIdAsync(id, cancellationToken);

        return quote is null
            ? TypedResults.NotFound()
            : TypedResults.Ok(ToResponse(quote));
    }

    private static async Task<Results<NoContent, NotFound>> DeleteAsync(
        int id,
        IQuoteRepository quoteRepository,
        HybridCache cache,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var deleted = await quoteRepository.DeleteAsync(id, cancellationToken);
        if (deleted)
        {
            await InvalidateQuotesCacheAsync(cache, loggerFactory);
        }

        return deleted ? TypedResults.NoContent() : TypedResults.NotFound();
    }

    //Call only after the database change is saved. No cancellation token: the change is already
    //committed, so a client that disconnects now must not leave the old pages in the cache.
    private static async Task InvalidateQuotesCacheAsync(HybridCache cache, ILoggerFactory loggerFactory)
    {
        try
        {
            await cache.RemoveByTagAsync(QuotesCacheTag);
        }
        catch (Exception exception)
        {
            //This instance's cache is already invalidated; only Redis was not reached. Failing the request
            //would make the client retry a write that succeeded.
            loggerFactory.CreateLogger(typeof(QuoteEndpoints))
                .LogError(exception, "Could not invalidate cached quotes in Redis");
        }
    }

    private static QuoteResponse ToResponse(Quote quote) =>
        new(quote.Id, quote.Author, quote.Content);
}
