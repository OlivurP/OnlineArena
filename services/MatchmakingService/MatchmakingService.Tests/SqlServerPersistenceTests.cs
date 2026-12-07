using MatchmakingService.Domain;
using Microsoft.Data.SqlClient;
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
