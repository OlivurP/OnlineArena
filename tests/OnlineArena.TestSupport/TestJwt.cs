using AuthService.Domain;
using AuthService.Services;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Shared.Auth;

namespace OnlineArena.Tests;

public static class TestJwt
{
    public const string Secret = "test-only-secret-0123456789abcdef-0123456789";

    public static JwtOptions CreateOptions(string secret = Secret) => new() { Secret = secret };

    public static TokenService CreateTokenService() => new(Options.Create(CreateOptions()));

    public static string CreateAccessToken(string username, string role = Roles.Player, Guid? userId = null) =>
        CreateTokenService().CreateAccessToken(new User
        {
            Id = userId ?? Guid.NewGuid(),
            Username = username,
            PasswordHash = "-",
            Role = role
        }).Token;

    /// <summary>Korrekt signeret token der udløb for længe siden (langt uden for ClockSkew).</summary>
    public static string CreateExpiredAccessToken(string username)
    {
        var options = CreateOptions();
        var issued = DateTime.UtcNow.AddHours(-2);
        return new JsonWebTokenHandler().CreateToken(new Microsoft.IdentityModel.Tokens.SecurityTokenDescriptor
        {
            Issuer = options.Issuer,
            Audience = options.Audience,
            IssuedAt = issued,
            NotBefore = issued,
            Expires = issued.AddMinutes(15),
            SigningCredentials = new Microsoft.IdentityModel.Tokens.SigningCredentials(
                options.CreateSigningKey(), Microsoft.IdentityModel.Tokens.SecurityAlgorithms.HmacSha256),
            Claims = new Dictionary<string, object>
            {
                ["sub"] = Guid.NewGuid().ToString(),
                ["name"] = username,
                ["role"] = Roles.Player
            }
        });
    }
}
