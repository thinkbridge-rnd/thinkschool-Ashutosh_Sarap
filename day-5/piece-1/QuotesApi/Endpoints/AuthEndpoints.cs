using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using QuotesApi.Auth;
using QuotesApi.Data;
using QuotesApi.Models;

namespace QuotesApi.Endpoints;

public static class AuthEndpoints
{
    //Verified when the email is unknown, so both failure paths take about the same time
    private static readonly string DummyPasswordHash =
        BCrypt.Net.BCrypt.HashPassword("dummy-password-for-timing");

    public static WebApplication MapAuthEndpoints(this WebApplication app)
    {
        var authGroup = app.MapGroup("/api/auth");

        authGroup.MapPost("/login", LoginAsync);
        authGroup.MapPost("/refresh", RefreshAsync);
        authGroup.MapPost("/logout", LogoutAsync);

        return app;
    }

    private static async Task<Results<Ok<LoginResponse>, UnauthorizedHttpResult>> LoginAsync(
        LoginRequest request,
        AppDbContext dbContext,
        RefreshTokenService refreshTokenService,
        CancellationToken cancellationToken)
    {
        var email = request.Email.Trim();
        var user = await dbContext.Users
            .AsNoTracking()
            .FirstOrDefaultAsync(u => u.Email == email, cancellationToken);

        var passwordValid = BCrypt.Net.BCrypt.Verify(
            request.Password,
            user?.PasswordHash ?? DummyPasswordHash);

        //Same response for unknown email and wrong password, so callers cannot tell which was wrong
        if (user is null || !passwordValid)
        {
            return TypedResults.Unauthorized();
        }

        var response = await refreshTokenService.IssueAsync(user, cancellationToken);
        return TypedResults.Ok(response);
    }

    //Unknown, expired, revoked and reused tokens all get the same 401, so callers learn nothing
    private static async Task<Results<Ok<LoginResponse>, UnauthorizedHttpResult>> RefreshAsync(
        RefreshTokenRequest request,
        RefreshTokenService refreshTokenService,
        CancellationToken cancellationToken)
    {
        var response = await refreshTokenService.RefreshAsync(
            request.RefreshToken,
            cancellationToken);

        return response is null
            ? TypedResults.Unauthorized()
            : TypedResults.Ok(response);
    }

    //Always 204, even for an unknown token, so logout cannot be used to probe for valid tokens
    private static async Task<NoContent> LogoutAsync(
        RefreshTokenRequest request,
        RefreshTokenService refreshTokenService,
        CancellationToken cancellationToken)
    {
        await refreshTokenService.LogoutAsync(request.RefreshToken, cancellationToken);
        return TypedResults.NoContent();
    }
}
