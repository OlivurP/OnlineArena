using AuthService.Domain;
using AuthService.Services;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OnlineArena.Tests.Infrastructure;
using Shared.Hosting;
using Testcontainers.MsSql;

namespace OnlineArena.Tests;

public sealed class SqlServerFixture : IAsyncLifetime
{
    private MsSqlContainer? _container;
    public string ConnectionString => _container!.GetConnectionString();

    public async Task InitializeAsync()
    {
        if (!DockerFactAttribute.ShouldRun) return;
        _container = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest")
            .WithPassword("OnlineArena_Test!2026")
            .Build();
        await _container.StartAsync();
        var connectionString = new SqlConnectionStringBuilder(ConnectionString)
        {
            InitialCatalog = "arena",
            TrustServerCertificate = true
        }.ConnectionString;
        var factory = new SqlServerConnectionFactory(connectionString);
        await using var services = new ServiceCollection().AddSingleton(factory).BuildServiceProvider();
        await services.InitializeSqlServerAsync("auth", SqlServerUserRepository.Schema);
    }

    public async Task DisposeAsync()
    {
        if (_container is not null) await _container.DisposeAsync();
    }
}

[Trait("Category", TestCategories.Integration)]
public sealed class SqlServerPersistenceTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
{
    private SqlServerConnectionFactory CreateFactory() => new(new SqlConnectionStringBuilder(fixture.ConnectionString)
    {
        InitialCatalog = "arena",
        TrustServerCertificate = true
    }.ConnectionString);

    [DockerFact]
    public async Task AdminSeed_DoesNotOverwriteExistingAccount()
    {
        var factory = CreateFactory();
        await using var services = new ServiceCollection().AddSingleton(factory).BuildServiceProvider();
        await services.InitializeSqlServerAsync("auth", SqlServerUserRepository.Schema);
        var repository = new SqlServerUserRepository(factory);
        var original = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            { ["Seed:AdminPassword"] = "original-password" }).Build();
        var changed = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            { ["Seed:AdminPassword"] = "changed-password" }).Build();
        await repository.SeedAdminAsync(original);
        await repository.SeedAdminAsync(changed);
        var admin = await repository.GetByUsernameAsync("ADMIN");
        Assert.NotNull(admin);
        Assert.True(BCrypt.Net.BCrypt.Verify("original-password", admin.PasswordHash));
        Assert.False(BCrypt.Net.BCrypt.Verify("changed-password", admin.PasswordHash));
    }

    [DockerFact]
    public async Task Accounts_PersistAndRefreshTokenCanOnlyBeUsedOnce()
    {
        var username = "user" + Guid.NewGuid().ToString("N");
        string refreshToken;
        var first = new AccountService(new SqlServerUserRepository(CreateFactory()), AuthTestJwt.CreateTokenService());
        var registered = await first.RegisterAsync(username, "secret123");
        Assert.Equal(AuthStatus.Success, registered.Status);
        refreshToken = registered.Tokens!.RefreshToken;
        Assert.Equal(AuthStatus.UsernameTaken, (await first.RegisterAsync(username.ToUpperInvariant(), "secret123")).Status);

        var accounts = new AccountService(new SqlServerUserRepository(CreateFactory()), AuthTestJwt.CreateTokenService());
        var results = await Task.WhenAll(accounts.RefreshAsync(refreshToken), accounts.RefreshAsync(refreshToken));
        Assert.Single(results, r => r.Status == AuthStatus.Success);
        Assert.Single(results, r => r.Status == AuthStatus.InvalidRefreshToken);
        Assert.Equal(AuthStatus.Success, (await accounts.LoginAsync(username.ToUpperInvariant(), "secret123")).Status);
    }
}
