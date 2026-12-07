using AuthService.Services;
using Microsoft.Extensions.Options;
using Shared.Auth;

namespace OnlineArena.Tests;

internal static class AuthTestJwt
{
    public static TokenService CreateTokenService() => new(Options.Create(TestJwt.CreateOptions()));
}
