using System.Collections.Concurrent;
using Shared.Auth;

namespace AuthService.Domain;

public sealed class User
{
    public Guid Id { get; init; }
    public required string Username { get; init; }
    public required string PasswordHash { get; init; }
    public required string Role { get; init; }
    public string? RefreshTokenHash { get; set; }
    public DateTime? RefreshTokenExpiresUtc { get; set; }
}

public interface IUserRepository
{
    Task<User?> GetByUsernameAsync(string username);
    Task<User?> GetByRefreshTokenHashAsync(string refreshTokenHash);
    Task<bool> TryAddAsync(User user);
    Task UpdateAsync(User user);
    Task<bool> TryRotateRefreshTokenAsync(Guid userId, string oldHash, string newHash, DateTime expiresUtc);
}

public sealed class InMemoryUserRepository : IUserRepository
{
    private readonly ConcurrentDictionary<string, User> _users = new(StringComparer.OrdinalIgnoreCase);

    public InMemoryUserRepository(IConfiguration configuration, ILogger<InMemoryUserRepository> logger)
    {
        var adminPassword = configuration["Seed:AdminPassword"];
        if (string.IsNullOrWhiteSpace(adminPassword))
        {
            logger.LogInformation("Ingen Seed:AdminPassword – admin-bruger oprettes ikke");
            return;
        }

        _users["admin"] = new User
        {
            Id = Guid.NewGuid(),
            Username = "admin",
            PasswordHash = BCrypt.Net.BCrypt.HashPassword(adminPassword),
            Role = Roles.Admin
        };
    }

    public Task<User?> GetByUsernameAsync(string username) =>
        Task.FromResult(_users.GetValueOrDefault(username));

    public Task<User?> GetByRefreshTokenHashAsync(string refreshTokenHash) =>
        Task.FromResult(_users.Values.FirstOrDefault(u => u.RefreshTokenHash == refreshTokenHash));

    public Task<bool> TryAddAsync(User user) => Task.FromResult(_users.TryAdd(user.Username, user));

    public Task UpdateAsync(User user)
    {
        _users[user.Username] = user;
        return Task.CompletedTask;
    }

    public Task<bool> TryRotateRefreshTokenAsync(Guid userId, string oldHash, string newHash, DateTime expiresUtc)
    {
        lock (_users)
        {
            var user = _users.Values.FirstOrDefault(u => u.Id == userId && u.RefreshTokenHash == oldHash &&
                u.RefreshTokenExpiresUtc > DateTime.UtcNow);
            if (user is null) return Task.FromResult(false);
            user.RefreshTokenHash = newHash;
            user.RefreshTokenExpiresUtc = expiresUtc;
            return Task.FromResult(true);
        }
    }
}
