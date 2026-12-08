using System.Buffers.Text;
using System.Security.Cryptography;

namespace QuotesApi.Auth;

//Creates opaque random refresh tokens; unlike a JWT they carry no data and have no signature
public static class RefreshTokenGenerator
{
    private const int TokenBytes = 32;

    public static string Create() =>
        Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(TokenBytes));
}
