using Microsoft.AspNetCore.Authorization;
using QuotesApi.Repositories;

namespace QuotesApi.Auth;

//Marker for the rule "a user may delete only their own quote"; the logic lives in QuoteOwnerHandler
public sealed class QuoteOwnerRequirement : IAuthorizationRequirement;

public sealed class QuoteOwnerHandler(IQuoteRepository quoteRepository)
    : AuthorizationHandler<QuoteOwnerRequirement>
{
    protected override async Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        QuoteOwnerRequirement requirement)
    {
        //For endpoint authorization the resource is the current HttpContext
        if (context.Resource is not HttpContext httpContext ||
            !int.TryParse(httpContext.GetRouteValue("id")?.ToString(), out var quoteId))
        {
            return;
        }

        var quote = await quoteRepository.GetByIdAsync(quoteId, httpContext.RequestAborted);

        //A missing quote is not an authorization question; let the endpoint return 404
        if (quote is null)
        {
            context.Succeed(requirement);
            return;
        }

        var userId = context.User.GetUserId();

        if (userId is not null && userId == quote.OwnerId)
        {
            context.Succeed(requirement);
        }

        //Not calling Succeed leaves the requirement unmet, which produces 403
    }
}
