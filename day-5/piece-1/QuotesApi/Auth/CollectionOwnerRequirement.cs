using Microsoft.AspNetCore.Authorization;
using QuotesApi.Repositories;

namespace QuotesApi.Auth;

//Marker for the rule "a user may change only their own collection"; the logic lives in CollectionOwnerHandler
public sealed class CollectionOwnerRequirement : IAuthorizationRequirement;

public sealed class CollectionOwnerHandler(ICollectionRepository collectionRepository)
    : AuthorizationHandler<CollectionOwnerRequirement>
{
    protected override async Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        CollectionOwnerRequirement requirement)
    {
        //For endpoint authorization the resource is the current HttpContext
        if (context.Resource is not HttpContext httpContext ||
            !int.TryParse(httpContext.GetRouteValue("id")?.ToString(), out var collectionId))
        {
            return;
        }

        var collection = await collectionRepository.GetByIdAsync(
            collectionId,
            httpContext.RequestAborted);

        //A missing collection is not an authorization question; let the endpoint return 404
        if (collection is null)
        {
            context.Succeed(requirement);
            return;
        }

        var userId = context.User.GetUserId();

        if (userId is not null && userId == collection.OwnerId)
        {
            context.Succeed(requirement);
        }

        //Not calling Succeed leaves the requirement unmet, which produces 403
    }
}
