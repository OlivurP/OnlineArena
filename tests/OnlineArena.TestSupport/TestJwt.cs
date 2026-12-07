using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Shared.Auth;

namespace OnlineArena.Tests;

public static class TestJwt
{
    public const string Secret = "test-only-secret-0123456789abcdef-0123456789";

    public static JwtOptions CreateOptions(string secret = Secret) => new() { Secret = secret };

    public static string CreateAccessToken(
        string username, string role = Roles.Player, Guid? userId = null, string secret = Secret)
    {
        var options = CreateOptions(secret);
        var issued = DateTime.UtcNow;
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = options.Issuer,
            Audience = options.Audience,
            IssuedAt = issued,
            NotBefore = issued,
            Expires = issued.AddMinutes(options.AccessTokenMinutes),
            SigningCredentials = new SigningCredentials(options.CreateSigningKey(), SecurityAlgorithms.HmacSha256),
            Claims = new Dictionary<string, object>
            {
                ["sub"] = (userId ?? Guid.NewGuid()).ToString(),
                ["name"] = username,
                ["role"] = role
            }
        });
    }

    /// <summary>Korrekt signeret token der udløb for længe siden (langt uden for ClockSkew).</summary>
    public static string CreateExpiredAccessToken(string username)
    {
        var options = CreateOptions();
        var issued = DateTime.UtcNow.AddHours(-2);
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = options.Issuer,
            Audience = options.Audience,
            IssuedAt = issued,
            NotBefore = issued,
            Expires = issued.AddMinutes(15),
            SigningCredentials = new SigningCredentials(options.CreateSigningKey(), SecurityAlgorithms.HmacSha256),
            Claims = new Dictionary<string, object>
            {
                ["sub"] = Guid.NewGuid().ToString(),
                ["name"] = username,
                ["role"] = Roles.Player
            }
        });
    }
}
