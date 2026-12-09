using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.IdentityModel.Tokens;
using QuotesApi.Interfaces;
using QuotesApi.Models;

namespace QuotesApi.Auth;

//Creates short-lived, HS256-signed JWT access tokens
public sealed class JwtTokenGenerator(IConfiguration configuration, IClock clock)
{
    public static readonly TimeSpan AccessTokenLifetime = TimeSpan.FromMinutes(15);

    private const int MinKeyBytes = 32;

    private readonly SymmetricSecurityKey _signingKey = CreateSigningKey(
        configuration["Jwt:Key"]
            ?? throw new InvalidOperationException("JWT key is missing"));

    //Validated by the InternalJwt scheme, so a token minted for another system with the same key is rejected
    private readonly string _issuer = configuration["Jwt:Issuer"]
        ?? throw new InvalidOperationException("JWT issuer is missing");

    private readonly string _audience = configuration["Jwt:Audience"]
        ?? throw new InvalidOperationException("JWT audience is missing");

    //Shared with Program.cs so signing and validation always use the same key bytes
    public static SymmetricSecurityKey CreateSigningKey(string base64Key)
    {
        var keyBytes = Convert.FromBase64String(base64Key);

        if (keyBytes.Length < MinKeyBytes)
        {
            throw new InvalidOperationException(
                $"JWT key must be at least {MinKeyBytes} bytes.");
        }

        return new SymmetricSecurityKey(keyBytes);
    }

    public string CreateAccessToken(User user)
    {
        //The clock is injected rather than read from DateTime.UtcNow so tests can mint expired tokens
        var now = clock.UtcNow.UtcDateTime;

        var descriptor = new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(
            [
                new Claim(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
                new Claim(JwtRegisteredClaimNames.Email, user.Email),
                //Every signed-in user of this API may create quotes (see the "can-edit-quotes" policy)
                new Claim("scope", "quotes.write")
            ]),
            Issuer = _issuer,
            Audience = _audience,
            IssuedAt = now,
            NotBefore = now,
            Expires = now.Add(AccessTokenLifetime),
            SigningCredentials = new SigningCredentials(
                _signingKey,
                SecurityAlgorithms.HmacSha256)
        };

        var handler = new JwtSecurityTokenHandler();
        var token = handler.CreateToken(descriptor);
        return handler.WriteToken(token);
    }
}
