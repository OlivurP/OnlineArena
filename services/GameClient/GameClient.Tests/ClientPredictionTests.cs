using GameClient;
using Shared.Protocol;

namespace OnlineArena.Tests;

public class ClientPredictionTests
{
    [Fact]
    public void Reconcile_ReplaysInputsNotYetProcessedByServer()
    {
        var me = new PredictedPlayer();
        me.Reconcile(10, 10, 0);

        me.ApplyLocal(1, 1, 0);
        me.ApplyLocal(2, 1, 0);
        me.ApplyLocal(3, 1, 0);

        // Serveren har kun behandlet input #1
        me.Reconcile(10 + GameRules.SpeedPerInput, 10, lastProcessedInput: 1);

        Assert.Equal(10 + 3 * GameRules.SpeedPerInput, me.X, precision: 4);
        Assert.Equal(2, me.PendingCount);
    }

    [Fact]
    public void Reconcile_ServerCorrectionWins()
    {
        var me = new PredictedPlayer();
        me.ApplyLocal(1, 1, 0);

        // Serveren afviste bevægelsen (fx pga. input-rate-limit) – autoritativ position vinder
        me.Reconcile(0, 0, lastProcessedInput: 1);

        Assert.Equal(0f, me.X);
        Assert.Equal(0, me.PendingCount);
    }
}
