using System.Security.Claims;
using MediatR;
using Microsoft.AspNetCore.Http.HttpResults;
using QuotesApi.Auth;
using QuotesApi.Interfaces;
using QuotesApi.Messaging;
using QuotesApi.Models;
using QuotesApi.QuotesCommandQueries.Commands;
using QuotesApi.QuotesCommandQueries.Queries;
using QuotesApi.Repositories;
using System.Threading;

namespace QuotesApi.Endpoints;

public static class QuoteEndpoints
{
    private const int MaxPageSize = 100;

    //The longest a POST waits for Service Bus; the SDK's own retries could take minutes
    private static readonly TimeSpan PublishTimeout = TimeSpan.FromSeconds(10);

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
        ISender sender,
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

        var response = await sender.Send(new GetQuotesQuery(page, size), cancellationToken);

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
        IQuoteEventPublisher eventPublisher,
        IIdGenerator idGenerator,
        IClock clock,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        //The request body is validated before this runs; domain rules run in the handler (Quote.Create)
        var command = new CreateQuoteCommand(
            request.Author,
            request.Text,
            user.GetUserId() ?? string.Empty);

        var createdQuote = await sender.Send(command, cancellationToken);

        var quoteEvent = new QuoteCreatedEvent(
            idGenerator.NewId(),
            createdQuote.Id,
            createdQuote.Author,
            clock.UtcNow);

        //DUAL WRITE: the quote is committed in SQL, and publishing is a second, separate write. If it
        //fails, or the process dies in between, the event is lost. The Outbox Pattern would fix that.
        //Still answer 201: the quote exists, and an error would make clients retry and create it twice.
        //Not linked to the request's token: a client that disconnects now must not lose the event.
        using var publishTimeout = new CancellationTokenSource(PublishTimeout);
        try
        {
            await eventPublisher.PublishAsync(quoteEvent, publishTimeout.Token);
        }
        catch (Exception exception)
        {
            loggerFactory.CreateLogger(typeof(QuoteEndpoints)).LogError(
                exception,
                "Quote {QuoteId} was saved but its event {MessageId} was not published",
                createdQuote.Id,
                quoteEvent.MessageId);
        }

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
        CancellationToken cancellationToken)
    {
        var deleted = await quoteRepository.DeleteAsync(id, cancellationToken);
        return deleted ? TypedResults.NoContent() : TypedResults.NotFound();
    }

    private static QuoteResponse ToResponse(Quote quote) =>
        new(quote.Id, quote.Author, quote.Content);
}
