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

        return app;
    }

    private static async Task<Results<Ok<LoginResponse>, UnauthorizedHttpResult>> LoginAsync(
        LoginRequest request,
        AppDbContext dbContext,
        JwtTokenGenerator jwtTokenGenerator,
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

        var response = new LoginResponse(
            jwtTokenGenerator.CreateAccessToken(user),
            RefreshTokenGenerator.Create(),
            (int)JwtTokenGenerator.AccessTokenLifetime.TotalSeconds);

        return TypedResults.Ok(response);
    }
}
