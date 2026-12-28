using System.Security.Claims;
using MediatR;
using Microsoft.AspNetCore.Http.HttpResults;
using QuotesApi.Auth;
using QuotesApi.BackgroundJobs;
using QuotesApi.Models;
using QuotesApi.QuotesCommandQueries.Commands;
using QuotesApi.QuotesCommandQueries.Queries;
using QuotesApi.Repositories;
using System.Threading;

namespace QuotesApi.Endpoints;

public static class QuoteEndpoints
{
    private const int MaxPageSize = 100;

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
        IQuoteJobQueue jobQueue,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        //The request body is validated before this runs; domain rules run in the handler (Quote.Create)
        var command = new CreateQuoteCommand(
            request.Author,
            request.Text,
            user.GetUserId() ?? string.Empty);

        var createdQuote = await sender.Send(command, cancellationToken);

        //The quote is saved. This waits only for a free queue slot, never for the job itself.
        //If the client disconnects during that wait, the quote stays saved but its job is lost.
        await jobQueue.EnqueueAsync(new QuoteCreatedJob(createdQuote.Id), cancellationToken);

        loggerFactory.CreateLogger(typeof(QuoteEndpoints)).LogInformation(
            "Enqueued background job for quote {QuoteId}",
            createdQuote.Id);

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
