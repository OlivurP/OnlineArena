using Microsoft.Data.SqlClient;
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
        await services.InitializeSqlServerAsync("stats", SqlServerStatsStore.Schema);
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
}
