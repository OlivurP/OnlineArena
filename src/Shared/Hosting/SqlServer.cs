using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;

namespace Shared.Hosting;

public sealed class SqlServerConnectionFactory(string connectionString)
{
    private readonly SqlConnectionStringBuilder _connection = new(connectionString);
    public string DatabaseName => _connection.InitialCatalog;
    public SqlConnection CreateConnection() => new(_connection.ConnectionString);
    public SqlConnection CreateMasterConnection()
    {
        var connection = new SqlConnectionStringBuilder(_connection.ConnectionString) { InitialCatalog = "master" };
        return new SqlConnection(connection.ConnectionString);
    }
}

public static class SqlServerHosting
{
    public static void AddSqlServer(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("SqlServer");
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new InvalidOperationException("ConnectionStrings:SqlServer mangler.");

        var connection = new SqlConnectionStringBuilder(connectionString);
        if (string.IsNullOrWhiteSpace(connection.InitialCatalog))
            throw new InvalidOperationException("ConnectionStrings:SqlServer skal angive en database.");
        var password = configuration["SqlServer:Password"];
        if (password is not null) connection.Password = password;
        services.AddSingleton(new SqlServerConnectionFactory(connection.ConnectionString));
        services.AddHealthChecks().AddCheck<SqlServerHealthCheck>("sqlserver", tags: ["ready"]);
    }

    public static async Task InitializeSqlServerAsync(this IServiceProvider services, string resourceName, string sql)
    {
        var factory = services.GetRequiredService<SqlServerConnectionFactory>();
        await EnsureDatabaseAsync(factory);
        await using var connection = factory.CreateConnection();
        await connection.OpenAsync();
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync();
        await using (var lockCommand = new SqlCommand("DECLARE @result int; EXEC @result = sp_getapplock @Resource = @resource, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 30000; IF @result < 0 THROW 51000, 'Could not acquire schema initialization lock.', 1;", connection, transaction))
        {
            lockCommand.Parameters.AddWithValue("@resource", resourceName);
            await lockCommand.ExecuteNonQueryAsync();
        }
        await using (var command = new SqlCommand(sql, connection, transaction))
            await command.ExecuteNonQueryAsync();
        await transaction.CommitAsync();
    }

    private static async Task EnsureDatabaseAsync(SqlServerConnectionFactory factory)
    {
        await using var connection = factory.CreateMasterConnection();
        await connection.OpenAsync();
        var resource = "OnlineArena:database:" + factory.DatabaseName;
        await using (var acquire = new SqlCommand("DECLARE @result int; EXEC @result = sp_getapplock @Resource = @resource, @LockMode = 'Exclusive', @LockOwner = 'Session', @LockTimeout = 30000; IF @result < 0 THROW 51000, 'Could not acquire database creation lock.', 1;", connection))
        {
            acquire.Parameters.AddWithValue("@resource", resource);
            await acquire.ExecuteNonQueryAsync();
        }
        try
        {
            await using var create = new SqlCommand("IF DB_ID(@database) IS NULL BEGIN DECLARE @statement nvarchar(max) = N'CREATE DATABASE ' + QUOTENAME(@database); EXEC sp_executesql @statement; END;", connection);
            create.Parameters.AddWithValue("@database", factory.DatabaseName);
            await create.ExecuteNonQueryAsync();
        }
        finally
        {
            await using var release = new SqlCommand("EXEC sp_releaseapplock @Resource = @resource, @LockOwner = 'Session';", connection);
            release.Parameters.AddWithValue("@resource", resource);
            await release.ExecuteNonQueryAsync();
        }
    }

    public static async Task<T> RetrySqlServerAsync<T>(Func<Task<T>> action, ILogger logger, CancellationToken ct)
    {
        var delay = TimeSpan.FromSeconds(1);
        while (true)
        {
            try { return await action(); }
            catch (Exception ex) when (!ct.IsCancellationRequested &&
                (ex is SqlException { IsTransient: true } || ex is TimeoutException))
            {
                logger.LogWarning(ex, "SQL Server er midlertidigt utilgængelig; prøver igen om {Delay}s", delay.TotalSeconds);
                await Task.Delay(delay, ct);
                delay = TimeSpan.FromSeconds(Math.Min(delay.TotalSeconds * 2, 30));
            }
        }
    }
}

public sealed class SqlServerHealthCheck(SqlServerConnectionFactory factory) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            await using var connection = factory.CreateConnection();
            await connection.OpenAsync(cancellationToken);
            await using var command = new SqlCommand("SELECT 1", connection);
            await command.ExecuteScalarAsync(cancellationToken);
            return HealthCheckResult.Healthy();
        }
        catch (SqlException ex)
        {
            return HealthCheckResult.Unhealthy("SQL Server er ikke tilgængelig", ex);
        }
    }
}
