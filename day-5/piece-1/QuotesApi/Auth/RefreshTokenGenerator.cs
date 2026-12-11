using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace QuotesApi.Auth;

//Creates opaque random refresh tokens; unlike a JWT they carry no data and have no signature
public static class RefreshTokenGenerator
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(7);

    private const int TokenBytes = 32;

    public static string Create() =>
        Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(TokenBytes));

    //Tokens hold 256 random bits, so a fast unsalted SHA-256 is safe here (unlike passwords),
    //and being deterministic it lets the database find a token by its hash
    public static string Hash(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}
