using Shared.Contracts;
using StatsService.Domain;

namespace OnlineArena.Tests;

public class StatsStoreTests
{
    [Fact]
    public void Apply_SameMessageTwice_IsCountedOnce()
    {
        var store = new StatsStore();
        var evt = new MatchEnded(Guid.NewGuid(), Guid.NewGuid(), "gs-1",
            [new PlayerResult("alice", 5), new PlayerResult("bob", 3)], DateTime.UtcNow);

        Assert.True(store.Apply(evt));
        Assert.False(store.Apply(evt)); // genlevering fra RabbitMQ

        var alice = store.Get("alice")!;
        Assert.Equal(1, alice.MatchesPlayed);
        Assert.Equal(1, alice.Wins);
        Assert.Equal(0, store.Get("bob")!.Wins);
    }

    [Fact]
    public void Leaderboard_OrdersByWinsThenScore()
    {
        var store = new StatsStore();
        store.Apply(new MatchEnded(Guid.NewGuid(), Guid.NewGuid(), "gs", [new("a", 1), new("b", 9)], DateTime.UtcNow));
        store.Apply(new MatchEnded(Guid.NewGuid(), Guid.NewGuid(), "gs", [new("a", 1), new("c", 2)], DateTime.UtcNow));

        Assert.Equal("b", store.Leaderboard(10)[0].Username);
    }
}
