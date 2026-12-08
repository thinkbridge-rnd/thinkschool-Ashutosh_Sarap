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

//Tokens returned after a successful login; ExpiresIn is the access token lifetime in seconds
public sealed record LoginResponse(
    [property: JsonPropertyName("access_token")] string AccessToken,
    [property: JsonPropertyName("refresh_token")] string RefreshToken,
    [property: JsonPropertyName("expires_in")] int ExpiresIn);
