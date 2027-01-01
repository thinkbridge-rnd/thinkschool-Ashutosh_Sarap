using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;

namespace QuotesApi.Auth;

//Two identities can arrive on one request, and they are validated separately:
//- the calling workload (quotes-bff), proven by its Managed Identity token in "Authorization";
//- the logged-in user, proven by their own JWT in "X-User-Authorization".
//The workload may only pass requests on. It never counts as a user, so it cannot create, read by id
//or delete anything without a valid user token next to its own.
public static class WorkloadIdentity
{
    public const string RequiredSetting = "WorkloadIdentity:Required";
    public const string UserTokenHeader = "X-User-Authorization";

    //App role on the API's Entra app registration, assigned only to quotes-bff's Managed Identity
    public const string ProxyRole = "Quotes.Proxy";

    //Lets quotes-bff tell "the proxy was rejected" (its problem) from "the user was" (sign in again)
    public const string Realm = "quotes-workload";

    //When the workload is required, "Authorization" belongs to it and never holds the user's token
    public static string? GetUserToken(HttpRequest request, bool workloadRequired)
    {
        const string prefix = "Bearer ";
        var header = (workloadRequired
            ? request.Headers[UserTokenHeader]
            : request.Headers.Authorization).FirstOrDefault();

        return header?.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) == true
            ? header[prefix.Length..].Trim()
            : null;
    }

    //Everything under /api needs an authorized workload; /health stays open for the platform's probes
    public static IApplicationBuilder UseRequiredWorkloadIdentity(this IApplicationBuilder app) =>
        app.UseWhen(
            context => context.Request.Path.StartsWithSegments("/api"),
            branch => branch.Use(async (context, next) =>
            {
                var result = await context.AuthenticateAsync(AuthSchemes.Workload);
                if (!result.Succeeded)
                {
                    await RejectAsync(context, StatusCodes.Status401Unauthorized, "A valid workload token is required.");
                    return;
                }

                //"scp" marks a token issued for a user; the role alone must not let one through here
                var caller = result.Principal;
                if (caller.HasClaim(c => c.Type == "scp") || !caller.HasClaim("roles", ProxyRole))
                {
                    await RejectAsync(context, StatusCodes.Status403Forbidden, "This workload is not allowed to call the API.");
                    return;
                }

                await next(context);
            }));

    private static Task RejectAsync(HttpContext context, int status, string detail)
    {
        context.Response.StatusCode = status;
        context.Response.Headers.WWWAuthenticate = $"Bearer realm=\"{Realm}\"";
        return context.Response.WriteAsJsonAsync(
            new ProblemDetails { Status = status, Title = "Workload not authorized.", Detail = detail },
            options: null,
            contentType: "application/problem+json",
            cancellationToken: context.RequestAborted);
    }
}
