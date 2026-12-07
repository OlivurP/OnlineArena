namespace MatchmakingService.Domain;

public sealed record MatchSummary(Guid MatchId, string ServerId, string? Winner, int Players, DateTime EndedAtUtc);

public interface IMatchHistory
{
    Task<bool> TryAddAsync(MatchSummary summary, CancellationToken ct = default);
    Task<IReadOnlyList<MatchSummary>> RecentAsync(CancellationToken ct = default);
}

/// <summary>In-memory matchhistorik til tests.</summary>
public sealed class MatchHistory : IMatchHistory
{
    private const int MaxEntries = 50;
    private readonly object _lock = new();
    private readonly LinkedList<MatchSummary> _matches = new();

    /// <returns>false hvis matchet allerede er registreret (idempotent ved genlevering).</returns>
    public bool TryAdd(MatchSummary summary)
    {
        lock (_lock)
        {
            if (_matches.Any(m => m.MatchId == summary.MatchId)) return false;
            _matches.AddFirst(summary);
            if (_matches.Count > MaxEntries) _matches.RemoveLast();
            return true;
        }
    }

    public IReadOnlyList<MatchSummary> Recent()
    {
        lock (_lock) return _matches.ToList();
    }

    public Task<bool> TryAddAsync(MatchSummary summary, CancellationToken ct = default) => Task.FromResult(TryAdd(summary));
    public Task<IReadOnlyList<MatchSummary>> RecentAsync(CancellationToken ct = default) => Task.FromResult(Recent());
}
