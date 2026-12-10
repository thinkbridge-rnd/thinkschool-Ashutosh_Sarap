namespace QuotesApi.Auth;

//Settings from the "Jwt" configuration section. Key is a secret: it comes from User Secrets,
//environment variables or Key Vault, never from appsettings.json.
public sealed class JwtOptions
{
    public const string SectionName = "Jwt";

    public string? Key { get; set; }

    public string? Issuer { get; set; }

    public string? Audience { get; set; }

    public TimeSpan AccessTokenLifetime { get; set; }
}
