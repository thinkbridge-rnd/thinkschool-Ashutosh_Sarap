namespace QuotesApi.Auth;

//Authentication scheme names, shared by Program.cs and the scope check
public static class AuthSchemes
{
    //Tokens this API issues itself at /api/auth/login
    public const string Internal = "InternalJwt";

    //Access tokens issued by Microsoft Entra ID for the SPA
    public const string Entra = "EntraJwt";

    //Forwards each request to Internal or Entra based on the token's issuer
    public const string Smart = "SmartJwt";
}
