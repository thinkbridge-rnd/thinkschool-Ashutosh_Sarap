using System.Net.Http.Headers;
using Azure.Core;
using Azure.Identity;
using Yarp.ReverseProxy.Transforms;

namespace QuotesBff;

//Adds this app's own identity to every proxied request, next to the user's (never instead of it).
//The API validates both tokens; the user's is passed on unread. Tokens are never logged.
public static class WorkloadToken
{
    //Must match QuotesApi/Auth/WorkloadIdentity.cs
    public const string UserTokenHeader = "X-User-Authorization";
    public const string Realm = "quotes-workload";

    private static readonly object ItemKey = new();

    public static async Task AcquireAsync(HttpContext context, RequestDelegate next, string scope)
    {
        var credential = context.RequestServices.GetRequiredService<TokenCredential>();
        try
        {
            //Azure.Identity caches the token and renews it before it expires
            var token = await credential.GetTokenAsync(new TokenRequestContext([scope]), context.RequestAborted);
            context.Items[ItemKey] = token.Token;
        }
        catch (AuthenticationFailedException exception)
        {
            context.RequestServices.GetRequiredService<ILoggerFactory>()
                .CreateLogger(typeof(WorkloadToken))
                .LogError(exception, "Could not get a Managed Identity token for the Quotes API");
            await Results.Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "The Quotes API is not available right now.").ExecuteAsync(context);
            return;
        }

        await next(context);
    }

    public static ValueTask ApplyAsync(RequestTransformContext context)
    {
        var headers = context.ProxyRequest.Headers;
        var userAuthorization = context.HttpContext.Request.Headers.Authorization.ToString();

        //Drop what the browser sent under this name: only its Authorization header is the user's token
        headers.Remove(UserTokenHeader);
        if (userAuthorization.Length > 0)
        {
            headers.TryAddWithoutValidation(UserTokenHeader, userAuthorization);
        }

        headers.Remove("Cookie");
        headers.Authorization = new AuthenticationHeaderValue(
            "Bearer", (string)context.HttpContext.Items[ItemKey]!);
        return default;
    }

    //If the API rejects this proxy, the user did nothing wrong. Passing on the 401 would make the
    //Angular app end their session, so it becomes a 502.
    public static ValueTask HideRejectionAsync(ResponseTransformContext context)
    {
        var rejected = context.ProxyResponse?.Headers.WwwAuthenticate
            .Any(challenge => challenge.Parameter?.Contains($"realm=\"{Realm}\"") == true) == true;
        if (rejected)
        {
            context.HttpContext.RequestServices.GetRequiredService<ILoggerFactory>()
                .CreateLogger(typeof(WorkloadToken))
                .LogError("The Quotes API rejected this app's Managed Identity with {Status}", (int)context.ProxyResponse!.StatusCode);
            context.SuppressResponseBody = true;
            context.HttpContext.Response.Headers.Clear();
            context.HttpContext.Response.StatusCode = StatusCodes.Status502BadGateway;
        }

        return default;
    }
}
