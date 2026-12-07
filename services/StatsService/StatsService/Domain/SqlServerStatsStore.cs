using System.Data;
using Microsoft.Data.SqlClient;
using Shared.Contracts;
using Shared.Hosting;

namespace StatsService.Domain;

public sealed class SqlServerStatsStore(SqlServerConnectionFactory factory) : IStatsStore
{
    public const string Schema = """
        IF OBJECT_ID(N'dbo.stats_processed_messages', N'U') IS NULL
            CREATE TABLE dbo.stats_processed_messages (message_id uniqueidentifier NOT NULL CONSTRAINT PK_stats_processed_messages PRIMARY KEY);
        IF OBJECT_ID(N'dbo.stats_players', N'U') IS NULL
            CREATE TABLE dbo.stats_players (
                username_key nvarchar(256) NOT NULL CONSTRAINT PK_stats_players PRIMARY KEY,
                username nvarchar(256) NOT NULL,
                matches_played int NOT NULL,
                wins int NOT NULL,
                total_score int NOT NULL,
                best_score int NOT NULL
            );
        """;

    public async Task<bool> ApplyAsync(MatchEnded match, CancellationToken ct = default)
    {
        await using var connection = factory.CreateConnection();
        await connection.OpenAsync(ct);
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(ct);
        await using (var insert = new SqlCommand("INSERT INTO dbo.stats_processed_messages (message_id) VALUES (@id)", connection, transaction))
        {
            insert.Parameters.AddWithValue("@id", match.MessageId);
            try
            {
                await insert.ExecuteNonQueryAsync(ct);
            }
            catch (SqlException ex) when (ex.Number is 2601 or 2627)
            {
                await transaction.RollbackAsync(ct);
                return false;
            }
        }

        var topScore = match.Results.Count == 0 ? 0 : match.Results.Max(r => r.Score);
        foreach (var result in match.Results.OrderBy(r => r.Username.ToUpperInvariant(), StringComparer.Ordinal))
        {
            await using var command = new SqlCommand("""
                MERGE dbo.stats_players WITH (HOLDLOCK) AS target
                USING (SELECT @key AS username_key, @username AS username, @win AS wins, @score AS total_score, @best AS best_score) AS source
                ON target.username_key = source.username_key
                WHEN MATCHED THEN UPDATE SET
                    matches_played = target.matches_played + 1,
                    wins = target.wins + source.wins,
                    total_score = target.total_score + source.total_score,
                    best_score = CASE WHEN target.best_score > source.best_score THEN target.best_score ELSE source.best_score END
                WHEN NOT MATCHED THEN INSERT (username_key, username, matches_played, wins, total_score, best_score)
                    VALUES (source.username_key, source.username, 1, source.wins, source.total_score, source.best_score);
                """, connection, transaction);
            command.Parameters.Add("@key", SqlDbType.NVarChar, 256).Value = result.Username.ToUpperInvariant();
            command.Parameters.Add("@username", SqlDbType.NVarChar, 256).Value = result.Username;
            command.Parameters.AddWithValue("@win", topScore > 0 && result.Score == topScore ? 1 : 0);
            command.Parameters.AddWithValue("@score", result.Score);
            command.Parameters.AddWithValue("@best", Math.Max(0, result.Score));
            await command.ExecuteNonQueryAsync(ct);
        }
        await transaction.CommitAsync(ct);
        return true;
    }

    public async Task<IReadOnlyList<PlayerStatsView>> LeaderboardAsync(int top, CancellationToken ct = default)
    {
        await using var connection = factory.CreateConnection();
        await connection.OpenAsync(ct);
        await using var command = new SqlCommand("SELECT TOP (@top) username, matches_played, wins, total_score, best_score FROM dbo.stats_players ORDER BY wins DESC, total_score DESC", connection);
        command.Parameters.AddWithValue("@top", Math.Clamp(top, 1, 100));
        await using var reader = await command.ExecuteReaderAsync(ct);
        var players = new List<PlayerStatsView>();
        while (await reader.ReadAsync(ct)) players.Add(ReadPlayer(reader));
        return players;
    }

    public async Task<PlayerStatsView?> GetAsync(string username, CancellationToken ct = default)
    {
        await using var connection = factory.CreateConnection();
        await connection.OpenAsync(ct);
        await using var command = new SqlCommand("SELECT username, matches_played, wins, total_score, best_score FROM dbo.stats_players WHERE username_key = @key", connection);
        command.Parameters.Add("@key", SqlDbType.NVarChar, 256).Value = username.ToUpperInvariant();
        await using var reader = await command.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? ReadPlayer(reader) : null;
    }

    private static PlayerStatsView ReadPlayer(SqlDataReader reader) =>
        new(reader.GetString(0), reader.GetInt32(1), reader.GetInt32(2), reader.GetInt32(3), reader.GetInt32(4));
}
