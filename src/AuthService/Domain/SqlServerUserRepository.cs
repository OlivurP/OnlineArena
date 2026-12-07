using Microsoft.Data.SqlClient;
using Shared.Auth;
using Shared.Hosting;

namespace AuthService.Domain;

public sealed class SqlServerUserRepository(SqlServerConnectionFactory factory) : IUserRepository
{
    public const string Schema = """
        IF OBJECT_ID(N'dbo.arena_users', N'U') IS NULL
        BEGIN
            CREATE TABLE dbo.arena_users (
                id uniqueidentifier NOT NULL CONSTRAINT PK_arena_users PRIMARY KEY,
                username nvarchar(256) NOT NULL,
                username_key nvarchar(256) NOT NULL,
                password_hash nvarchar(256) NOT NULL,
                role nvarchar(32) NOT NULL,
                refresh_token_hash nvarchar(128) NULL,
                refresh_token_expires_utc datetime2 NULL,
                CONSTRAINT UQ_arena_users_username_key UNIQUE (username_key)
            );
            CREATE UNIQUE INDEX UX_arena_users_refresh_token_hash ON dbo.arena_users (refresh_token_hash) WHERE refresh_token_hash IS NOT NULL;
        END;
        """;

    public async Task SeedAdminAsync(IConfiguration configuration)
    {
        var password = configuration["Seed:AdminPassword"];
        if (string.IsNullOrWhiteSpace(password)) return;
        if (await GetByUsernameAsync("admin") is not null) return;
        await TryAddAsync(new User
        {
            Id = Guid.NewGuid(), Username = "admin", PasswordHash = BCrypt.Net.BCrypt.HashPassword(password), Role = Roles.Admin
        });
    }

    public Task<User?> GetByUsernameAsync(string username) => FindAsync("username_key", username.ToUpperInvariant());
    public Task<User?> GetByRefreshTokenHashAsync(string refreshTokenHash) => FindAsync("refresh_token_hash", refreshTokenHash);

    private async Task<User?> FindAsync(string column, string value)
    {
        await using var connection = factory.CreateConnection();
        await connection.OpenAsync();
        await using var command = new SqlCommand($"SELECT id, username, password_hash, role, refresh_token_hash, refresh_token_expires_utc FROM dbo.arena_users WHERE {column} = @value", connection);
        command.Parameters.AddWithValue("@value", value);
        await using var reader = await command.ExecuteReaderAsync();
        if (!await reader.ReadAsync()) return null;
        return new User
        {
            Id = reader.GetGuid(0), Username = reader.GetString(1), PasswordHash = reader.GetString(2), Role = reader.GetString(3),
            RefreshTokenHash = reader.IsDBNull(4) ? null : reader.GetString(4),
            RefreshTokenExpiresUtc = reader.IsDBNull(5) ? null : DateTime.SpecifyKind(reader.GetDateTime(5), DateTimeKind.Utc)
        };
    }

    public async Task<bool> TryAddAsync(User user)
    {
        await using var connection = factory.CreateConnection();
        await connection.OpenAsync();
        await using var command = new SqlCommand("INSERT INTO dbo.arena_users (id, username, username_key, password_hash, role) VALUES (@id, @username, @key, @password, @role)", connection);
        command.Parameters.AddWithValue("@id", user.Id);
        command.Parameters.AddWithValue("@username", user.Username);
        command.Parameters.AddWithValue("@key", user.Username.ToUpperInvariant());
        command.Parameters.AddWithValue("@password", user.PasswordHash);
        command.Parameters.AddWithValue("@role", user.Role);
        try
        {
            return await command.ExecuteNonQueryAsync() == 1;
        }
        catch (SqlException ex) when (ex.Number is 2601 or 2627 && ex.Message.Contains("UQ_arena_users_username_key", StringComparison.Ordinal))
        {
            return false;
        }
    }

    public async Task UpdateAsync(User user)
    {
        await using var connection = factory.CreateConnection();
        await connection.OpenAsync();
        await using var command = new SqlCommand("UPDATE dbo.arena_users SET refresh_token_hash = @hash, refresh_token_expires_utc = @expires WHERE id = @id", connection);
        command.Parameters.AddWithValue("@id", user.Id);
        command.Parameters.Add("@hash", System.Data.SqlDbType.NVarChar, 128).Value = (object?)user.RefreshTokenHash ?? DBNull.Value;
        command.Parameters.Add("@expires", System.Data.SqlDbType.DateTime2).Value = (object?)user.RefreshTokenExpiresUtc ?? DBNull.Value;
        if (await command.ExecuteNonQueryAsync() != 1) throw new InvalidOperationException("Brugeren findes ikke længere.");
    }

    public async Task<bool> TryRotateRefreshTokenAsync(Guid userId, string oldHash, string newHash, DateTime expiresUtc)
    {
        await using var connection = factory.CreateConnection();
        await connection.OpenAsync();
        await using var command = new SqlCommand("UPDATE dbo.arena_users SET refresh_token_hash = @new_hash, refresh_token_expires_utc = @expires WHERE id = @id AND refresh_token_hash = @old_hash AND refresh_token_expires_utc > SYSUTCDATETIME()", connection);
        command.Parameters.AddWithValue("@id", userId);
        command.Parameters.AddWithValue("@old_hash", oldHash);
        command.Parameters.AddWithValue("@new_hash", newHash);
        command.Parameters.Add("@expires", System.Data.SqlDbType.DateTime2).Value = expiresUtc;
        return await command.ExecuteNonQueryAsync() == 1;
    }
}
