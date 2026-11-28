using DndTray.Core;

namespace DndTray.Tests;

public class HubProtocolTests
{
    [Fact]
    public void Constants_match_protocol()
    {
        Assert.Equal("HELLO", HubProtocol.Hello);
        Assert.Equal("DND-HUB 1", HubProtocol.HelloReply);
        Assert.Equal("GET", HubProtocol.Get);
    }

    [Fact]
    public void Set_formats_command()
    {
        Assert.Equal("SET 1", HubProtocol.Set(true));
        Assert.Equal("SET 0", HubProtocol.Set(false));
    }

    [Fact]
    public void Parses_state_line()
    {
        Assert.True(HubProtocol.TryParseState("STATE on=1 link=0 src=button", out var state));
        Assert.Equal(new HubState(true, false, "button"), state);
    }

    [Fact]
    public void Tolerates_trailing_carriage_return()
    {
        Assert.True(HubProtocol.TryParseState("STATE on=0 link=1 src=phone\r", out var state));
        Assert.Equal(new HubState(false, true, "phone"), state);
    }

    [Theory]
    [InlineData("ERR")]
    [InlineData("STATE on=2 link=1 src=pc")]
    [InlineData("STATE on=1 link=1")]
    [InlineData("STATE on=1 link=1 src=pc extra")]
    [InlineData("# STATE on=1 link=1 src=pc")]
    [InlineData("")]
    public void Rejects_malformed(string line) => Assert.False(HubProtocol.TryParseState(line, out _));

    [Fact]
    public void Recognises_log_lines()
    {
        Assert.True(HubProtocol.IsLog("# hi"));
        Assert.False(HubProtocol.IsLog("STATE on=1 link=1 src=pc"));
    }
}
