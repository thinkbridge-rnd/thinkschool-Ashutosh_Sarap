using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using QuotesApi.Auth;
using QuotesApi.Interfaces;
using QuotesApi.Models;
using QuotesApi.Repositories;

namespace QuotesApi.Endpoints;


//Invariant violations surface as DomainException and are mapped by DomainExceptionHandler.
public static class CollectionEndpoints
{
    public static WebApplication MapCollectionEndpoints(this WebApplication app)
    {
        var collectionGroup = app.MapGroup("/api/collections");

        //Collections belong to the quotes API, so creating one needs the same write scope as a quote
        collectionGroup.MapPost("", CreateAsync).RequireAuthorization("can-edit-quotes");
        collectionGroup.MapGet("/{id:int}", GetByIdAsync);
        collectionGroup.MapPost("/{id:int}/items", AddItemAsync)
            .RequireAuthorization("can-edit-own-collection");
        collectionGroup.MapDelete("/{id:int}/items/{quoteId:int}", RemoveItemAsync)
            .RequireAuthorization("can-edit-own-collection");

        return app;
    }

    private static async Task<Created<CollectionResponse>> CreateAsync(
        CreateCollectionRequest request,
        ClaimsPrincipal user,
        ICollectionRepository collectionRepository,
        CancellationToken cancellationToken)
    {
        //The owner comes from the signed token, never from the request body, so it cannot be spoofed
        var collection = new Collection(request.Name, user.GetUserId() ?? string.Empty);

        await collectionRepository.AddAsync(collection, cancellationToken);

        return TypedResults.Created(
            $"/api/collections/{collection.Id}",
            ToResponse(collection));
    }

    private static async Task<Results<Ok<CollectionResponse>, NotFound>> GetByIdAsync(
        int id,
        ICollectionRepository collectionRepository,
        CancellationToken cancellationToken)
    {
        var collection = await collectionRepository.GetByIdAsync(id, cancellationToken);

        return collection is null
            ? TypedResults.NotFound()
            : TypedResults.Ok(ToResponse(collection));
    }

    private static async Task<Results<Ok<CollectionResponse>, NotFound<string>>> AddItemAsync(
        int id,
        AddCollectionItemRequest request,
        ICollectionRepository collectionRepository,
        IQuoteRepository quoteRepository,
        IClock clock,
        CancellationToken cancellationToken)
    {
        var collection = await collectionRepository.GetByIdAsync(id, cancellationToken);
        if (collection is null)
        {
            return TypedResults.NotFound($"Collection {id} was not found.");
        }

        //Quote is a separate aggregate, referenced by id only; check it exists
        var quote = await quoteRepository.GetByIdAsync(request.QuoteId, cancellationToken);
        if (quote is null)
        {
            return TypedResults.NotFound($"Quote {request.QuoteId} was not found.");
        }

        collection.AddItem(request.QuoteId, clock);
        await collectionRepository.UpdateAsync(collection, cancellationToken);

        return TypedResults.Ok(ToResponse(collection));
    }

    private static async Task<Results<NoContent, NotFound<string>>> RemoveItemAsync(
        int id,
        int quoteId,
        ICollectionRepository collectionRepository,
        CancellationToken cancellationToken)
    {
        var collection = await collectionRepository.GetByIdAsync(id, cancellationToken);
        if (collection is null)
        {
            return TypedResults.NotFound($"Collection {id} was not found.");
        }

        collection.RemoveItem(quoteId);
        await collectionRepository.UpdateAsync(collection, cancellationToken);

        return TypedResults.NoContent();
    }

    private static CollectionResponse ToResponse(Collection collection) =>
        new(
            collection.Id,
            collection.Name,
            collection.OwnerId,
            collection.Items
                .Select(item => new CollectionItemResponse(item.QuoteId, item.AddedAt))
                .ToArray());
}
