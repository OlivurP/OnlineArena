using System.Data;
using Microsoft.Data.SqlClient;
using Shared.Hosting;

namespace MatchmakingService.Domain;

public sealed class SqlServerMatchHistory(SqlServerConnectionFactory factory) : IMatchHistory
{
    public const string Schema = """
        IF OBJECT_ID(N'dbo.match_history', N'U') IS NULL
        BEGIN
            CREATE TABLE dbo.match_history (
                sequence bigint IDENTITY(1,1) NOT NULL,
                match_id uniqueidentifier NOT NULL CONSTRAINT PK_match_history PRIMARY KEY,
                server_id nvarchar(256) NOT NULL,
                winner nvarchar(256) NULL,
                players int NOT NULL,
                ended_at_utc datetime2 NOT NULL
            );
            CREATE INDEX IX_match_history_sequence ON dbo.match_history (sequence DESC);
        END;
        """;

    public async Task<bool> TryAddAsync(MatchSummary summary, CancellationToken ct = default)
    {
        await using var connection = factory.CreateConnection();
        await connection.OpenAsync(ct);
        await using var command = new SqlCommand("INSERT INTO dbo.match_history (match_id, server_id, winner, players, ended_at_utc) VALUES (@id, @server, @winner, @players, @ended)", connection);
        command.Parameters.AddWithValue("@id", summary.MatchId);
        command.Parameters.Add("@server", SqlDbType.NVarChar, 256).Value = summary.ServerId;
        command.Parameters.Add("@winner", SqlDbType.NVarChar, 256).Value = (object?)summary.Winner ?? DBNull.Value;
        command.Parameters.AddWithValue("@players", summary.Players);
        command.Parameters.Add("@ended", SqlDbType.DateTime2).Value = summary.EndedAtUtc;
        try
        {
            return await command.ExecuteNonQueryAsync(ct) == 1;
        }
        catch (SqlException ex) when (ex.Number is 2601 or 2627)
        {
            return false;
        }
    }

    public async Task<IReadOnlyList<MatchSummary>> RecentAsync(CancellationToken ct = default)
    {
        await using var connection = factory.CreateConnection();
        await connection.OpenAsync(ct);
        await using var command = new SqlCommand("SELECT TOP (50) match_id, server_id, winner, players, ended_at_utc FROM dbo.match_history ORDER BY sequence DESC", connection);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var matches = new List<MatchSummary>();
        while (await reader.ReadAsync(ct))
            matches.Add(new MatchSummary(reader.GetGuid(0), reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetString(2), reader.GetInt32(3), DateTime.SpecifyKind(reader.GetDateTime(4), DateTimeKind.Utc)));
        return matches;
    }
}
