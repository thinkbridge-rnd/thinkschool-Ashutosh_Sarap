using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using QuotesApi.Data;
using QuotesApi.Models;

namespace Quotes.Tests.Integration;

[Collection(SqlServerCollection.Name)]
public class AuthEndpointsTests(SqlServerContainerFixture sqlServer)
{
    [Fact]
    public async Task AuthLifecycle_LoginRefreshLogout_RotatesThenRevokesRefreshToken()
    {
        using var factory = new QuotesWebApplicationFactory(sqlServer.ConnectionString);
        using var client = factory.CreateClient();

        //Seed a user with a real BCrypt hash, exactly as a stored user row looks
        using (var scope = factory.Services.CreateScope())
        {
            var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            dbContext.Users.Add(new User
            {
                Email = "lifecycle@example.com",
                PasswordHash = BCrypt.Net.BCrypt.HashPassword("Correct-Horse-1")
            });
            await dbContext.SaveChangesAsync();
        }

        //Login
        var login = await client.PostAsJsonAsync(
            "/api/auth/login", new { email = "lifecycle@example.com", password = "Correct-Horse-1" });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var tokens = (await login.Content.ReadFromJsonAsync<LoginResponse>())!;
        Assert.Equal(900, tokens.ExpiresIn);
        //The access token is stamped by the app's IClock, i.e. the FakeClock
        Assert.Equal(factory.Clock.UtcNow.UtcDateTime.AddMinutes(15), new JsonWebToken(tokens.AccessToken).ValidTo);

        //Refresh: a new refresh token replaces the old one
        var refresh = await client.PostAsJsonAsync("/api/auth/refresh", new { refresh_token = tokens.RefreshToken });
        Assert.Equal(HttpStatusCode.OK, refresh.StatusCode);
        var rotated = (await refresh.Content.ReadFromJsonAsync<LoginResponse>())!;
        Assert.NotEqual(tokens.RefreshToken, rotated.RefreshToken);

        //Logout with the current refresh token
        var logout = await client.PostAsJsonAsync("/api/auth/logout", new { refresh_token = rotated.RefreshToken });
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);

        //The logged-out token can no longer be used
        var afterLogout = await client.PostAsJsonAsync("/api/auth/refresh", new { refresh_token = rotated.RefreshToken });
        Assert.Equal(HttpStatusCode.Unauthorized, afterLogout.StatusCode);
    }
}
