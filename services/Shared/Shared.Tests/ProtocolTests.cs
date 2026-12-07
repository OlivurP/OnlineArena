using Shared.Protocol;

namespace OnlineArena.Tests;

public class GameRulesTests
{
    [Fact]
    public void Move_ClampsToWorldBounds()
    {
        var (x, y) = GameRules.Move(0, 0, -1, -1);
        Assert.Equal(0f, x);
        Assert.Equal(0f, y);
    }

    [Fact]
    public void Move_DiagonalIsNotFasterThanStraight()
    {
        var (x, y) = GameRules.Move(10, 10, 1, 1);
        var distance = MathF.Sqrt((x - 10) * (x - 10) + (y - 10) * (y - 10));
        Assert.Equal(GameRules.SpeedPerInput, distance, precision: 4);
    }

    [Theory]
    [InlineData(float.NaN, 0)]
    [InlineData(float.PositiveInfinity, 0)]
    [InlineData(50f, 0)] // "speed hack": for stor værdi clampes
    public void Move_RejectsOrClampsMaliciousInput(float dx, float dy)
    {
        var (x, _) = GameRules.Move(10, 10, dx, dy);
        Assert.True(float.IsFinite(x));
        Assert.True(x - 10 <= GameRules.SpeedPerInput);
    }
}

public class NetCodecTests
{
    [Fact]
    public void RoundTrip_PreservesMessageType()
    {
        var bytes = NetCodec.Encode(new InputMessage(7, 1, -1));
        var decoded = Assert.IsType<InputMessage>(NetCodec.Decode(bytes));
        Assert.Equal(7, decoded.Sequence);

        Assert.IsType<LeaveMessage>(NetCodec.Decode(NetCodec.Encode(new LeaveMessage())));
    }

    [Fact]
    public void Decode_GarbageReturnsNull()
    {
        Assert.Null(NetCodec.Decode("{not json"u8));
        Assert.Null(NetCodec.Decode("""{"type":"hack"}"""u8));
    }
}
