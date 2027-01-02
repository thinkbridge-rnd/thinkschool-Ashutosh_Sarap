using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;

namespace QuotesApi.Auth;

//Checks a permission ("scope") the way each token type actually carries it:
//our own tokens use the "scope" claim, Entra access tokens use "scp".
//Both hold a space-separated list, e.g. "access_as_user quotes.write".
public static class ScopeAuthorization
{
    public const string QuotesWrite = "quotes.write";

    public static AuthorizationPolicyBuilder RequireScope(
        this AuthorizationPolicyBuilder policy,
        string scope) =>
        policy.RequireAssertion(context => HasScope(context.User, scope));

    public static bool HasScope(ClaimsPrincipal user, string scope) =>
        user.Identities.Any(identity =>
            identity.IsAuthenticated &&
            ScopeClaimType(identity) is { } claimType &&
            identity.FindAll(claimType).Any(claim =>
                claim.Value
                    .Split(' ', StringSplitOptions.RemoveEmptyEntries)
                    .Contains(scope, StringComparer.Ordinal)));

    //AuthenticationType is set per scheme in Program.cs. A claim name that the issuer of
    //this identity does not use for permissions is ignored, so a "scope" claim inside an
    //Entra token (or "scp" inside one of ours) never grants anything.
    private static string? ScopeClaimType(ClaimsIdentity identity) =>
        identity.AuthenticationType switch
        {
            AuthSchemes.Internal => "scope",
            AuthSchemes.Entra => "scp",
            _ => null
        };
}
