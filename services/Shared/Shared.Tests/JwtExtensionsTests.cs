using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Shared.Auth;

namespace OnlineArena.Tests;

public class JwtExtensionsTests
{
    private const string TestSecret = "test-only-secret-0123456789abcdef-0123456789";

    private static IServiceCollection Configure(string? secret)
    {
        var settings = new Dictionary<string, string?>();
        if (secret is not null) settings["Jwt:Secret"] = secret;
        var config = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        return new ServiceCollection().AddGameJwtAuthentication(config);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("too-short-secret")]
    public void MissingOrShortSecret_FailsAtStartup(string? secret)
    {
        Assert.Throws<InvalidOperationException>(() => Configure(secret));
    }

    [Fact]
    public void SecretKeyPresentWithNullValue_FailsAtStartupWithClearError()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Jwt:Secret"] = null })
            .Build();

        var ex = Assert.Throws<InvalidOperationException>(() => new ServiceCollection().AddGameJwtAuthentication(config));
        Assert.Contains("Jwt:Secret", ex.Message);
    }

    [Fact]
    public void ValidSecret_BindsJwtOptions()
    {
        using var provider = Configure(TestSecret).BuildServiceProvider();

        var options = provider.GetRequiredService<IOptions<JwtOptions>>().Value;

        Assert.Equal(TestSecret, options.Secret);
        Assert.Equal("online-arena-auth", options.Issuer);
    }
}
