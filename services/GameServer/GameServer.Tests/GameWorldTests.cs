using GameServer.Game;
using Shared.Protocol;

namespace OnlineArena.Tests;

public class GameWorldTests
{
    [Fact]
    public void ApplyInput_IgnoresOldAndDuplicateSequenceNumbers()
    {
        var world = new GameWorld(coinCount: 0, seed: 1);
        world.AddPlayer("p1", "alice", 10, 10);

        Assert.True(world.ApplyInput("p1", 2, 1, 0));
        Assert.False(world.ApplyInput("p1", 2, 1, 0)); // dublet
        Assert.False(world.ApplyInput("p1", 1, 1, 0)); // gammel pakke ankommet for sent

        var player = world.TryGetPlayer("p1")!;
        Assert.Equal(10 + GameRules.SpeedPerInput, player.X);
        Assert.Equal(2, player.LastProcessedInput);
    }

    [Fact]
    public void ApplyInput_CollectingCoinIncreasesScoreAndRespawnsCoin()
    {
        var world = new GameWorld(coinCount: 0, seed: 1);
        world.AddPlayer("p1", "alice", 10, 10);
        world.AddCoinAt(10.5f, 10);

        world.ApplyInput("p1", 1, 1, 0);

        Assert.Equal(1, world.TryGetPlayer("p1")!.Score);
        Assert.Single(world.CoinStates); // ny mønt er spawnet
    }

    [Fact]
    public void ApplyInput_UnknownPlayer_ReturnsFalse()
    {
        var world = new GameWorld(coinCount: 0);
        Assert.False(world.ApplyInput("ghost", 1, 1, 0));
    }
}
