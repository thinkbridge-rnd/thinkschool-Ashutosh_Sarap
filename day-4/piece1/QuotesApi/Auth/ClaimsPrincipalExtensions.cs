using System.Security.Claims;
using Microsoft.IdentityModel.JsonWebTokens;

namespace QuotesApi.Auth;

public static class ClaimsPrincipalExtensions
{
    //InternalJwt maps "sub" to NameIdentifier; EntraJwt keeps the raw "sub" (MapInboundClaims = false)
    public static string? GetUserId(this ClaimsPrincipal user) =>
        user.FindFirstValue(ClaimTypes.NameIdentifier)
        ?? user.FindFirstValue(JwtRegisteredClaimNames.Sub);
}
