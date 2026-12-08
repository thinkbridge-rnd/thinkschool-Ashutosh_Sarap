using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace QuotesApi.Models;

//Request body for logging in
public sealed record LoginRequest
{
    [Required(ErrorMessage = "Email is required.")]
    public string Email { get; init; } = string.Empty;

    [Required(ErrorMessage = "Password is required.")]
    public string Password { get; init; } = string.Empty;
}

//Request body for refreshing tokens or logging out
public sealed record RefreshTokenRequest
{
    [Required(ErrorMessage = "Refresh token is required.")]
    [JsonPropertyName("refresh_token")]
    public string RefreshToken { get; init; } = string.Empty;
}

//Tokens returned after a successful login or refresh; lifetimes are in seconds
public sealed record LoginResponse(
    [property: JsonPropertyName("access_token")] string AccessToken,
    [property: JsonPropertyName("refresh_token")] string RefreshToken,
    [property: JsonPropertyName("expires_in")] int ExpiresIn,
    [property: JsonPropertyName("refresh_token_expires_in")] int RefreshTokenExpiresIn);
