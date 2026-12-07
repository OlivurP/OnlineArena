using AuthService.Domain;
using AuthService.Services;
using MatchmakingService.Domain;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OnlineArena.Tests.Infrastructure;
using Shared.Contracts;
using Shared.Hosting;
using StatsService.Domain;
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
        await services.InitializeSqlServerAsync("stats", SqlServerStatsStore.Schema);
        await services.InitializeSqlServerAsync("matchmaking", SqlServerMatchHistory.Schema);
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
        var first = new AccountService(new SqlServerUserRepository(CreateFactory()), TestJwt.CreateTokenService());
        var registered = await first.RegisterAsync(username, "secret123");
        Assert.Equal(AuthStatus.Success, registered.Status);
        refreshToken = registered.Tokens!.RefreshToken;
        Assert.Equal(AuthStatus.UsernameTaken, (await first.RegisterAsync(username.ToUpperInvariant(), "secret123")).Status);

        var accounts = new AccountService(new SqlServerUserRepository(CreateFactory()), TestJwt.CreateTokenService());
        var results = await Task.WhenAll(accounts.RefreshAsync(refreshToken), accounts.RefreshAsync(refreshToken));
        Assert.Single(results, r => r.Status == AuthStatus.Success);
        Assert.Single(results, r => r.Status == AuthStatus.InvalidRefreshToken);
        Assert.Equal(AuthStatus.Success, (await accounts.LoginAsync(username.ToUpperInvariant(), "secret123")).Status);
    }

    [DockerFact]
    public async Task Statistics_ArePersistentAndDuplicateProcessingIsAtomic()
    {
        var username = "player" + Guid.NewGuid().ToString("N");
        var match = new MatchEnded(Guid.NewGuid(), Guid.NewGuid(), "gs", [new(username, 7)], DateTime.UtcNow);
        var first = new SqlServerStatsStore(CreateFactory());
        var results = await Task.WhenAll(first.ApplyAsync(match), first.ApplyAsync(match));
        Assert.Single(results, applied => applied);
        Assert.Single(results, applied => !applied);

        var persisted = new SqlServerStatsStore(CreateFactory());
        Assert.Equal(new PlayerStatsView(username, 1, 1, 7, 7), await persisted.GetAsync(username.ToUpperInvariant()));
        Assert.False(await persisted.ApplyAsync(match));
        Assert.Contains(await persisted.LeaderboardAsync(100), p => p.Username == username);
    }

    [DockerFact]
    public async Task Statistics_FailedEventRollsBackDeduplication()
    {
        var id = Guid.NewGuid();
        var username = "player" + Guid.NewGuid().ToString("N");
        var store = new SqlServerStatsStore(CreateFactory());
        var invalid = new MatchEnded(id, Guid.NewGuid(), "gs", [new(null!, 1)], DateTime.UtcNow);
        await Assert.ThrowsAsync<NullReferenceException>(() => store.ApplyAsync(invalid));
        var valid = invalid with { Results = [new(username, 1)] };
        Assert.True(await store.ApplyAsync(valid));
        Assert.Equal(1, (await store.GetAsync(username))!.MatchesPlayed);
    }

    [DockerFact]
    public async Task MatchHistory_PersistsDeduplicatesAndLimitsRecentResults()
    {
        var match = new MatchSummary(Guid.NewGuid(), "gs", "alice", 2, DateTime.UtcNow);
        Assert.True(await new SqlServerMatchHistory(CreateFactory()).TryAddAsync(match));
        var history = new SqlServerMatchHistory(CreateFactory());
        Assert.False(await history.TryAddAsync(match));
        Assert.Contains(await history.RecentAsync(), m => m.MatchId == match.MatchId);
        MatchSummary? newest = null;
        for (var i = 0; i < 51; i++)
        {
            newest = new MatchSummary(Guid.NewGuid(), "gs", null, 2, DateTime.UtcNow);
            Assert.True(await history.TryAddAsync(newest));
        }
        var recent = await history.RecentAsync();
        Assert.Equal(50, recent.Count);
        Assert.Equal(newest!.MatchId, recent[0].MatchId);
        Assert.DoesNotContain(recent, m => m.MatchId == match.MatchId);
        Assert.False(await history.TryAddAsync(match));
    }
}
