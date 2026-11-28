using DndTray.Core;

namespace DndTray.Tests;

public class TrayPresentationTests
{
    [Fact]
    public void Hub_missing_shows_not_connected_and_disables_toggle()
    {
        var p = TrayPresentation.For(hubConnected: false, state: null);

        Assert.Equal(TrayStatus.HubMissing, p.Status);
        Assert.Equal("Do Not Disturb Sign — Button hub not connected", p.Tooltip);
        Assert.Equal("Turn sign on", p.ToggleLabel);
        Assert.False(p.ToggleEnabled);
        Assert.Null(p.ToggleTarget);
    }

    [Fact]
    public void Connected_before_first_state_is_hub_missing() =>
        Assert.Null(TrayPresentation.For(hubConnected: true, state: null).ToggleTarget);

    [Fact]
    public void Disconnected_with_stale_state_is_hub_missing() =>
        Assert.Null(TrayPresentation.For(hubConnected: false, state: new HubState(true, true, "pc")).ToggleTarget);

    [Fact]
    public void On_offers_turning_off()
    {
        var p = TrayPresentation.For(true, new HubState(true, true, "button"));

        Assert.Equal(TrayStatus.On, p.Status);
        Assert.Equal("Do Not Disturb Sign — On", p.Tooltip);
        Assert.Equal("Turn sign off", p.ToggleLabel);
        Assert.True(p.ToggleEnabled);
        Assert.False(p.ToggleTarget);
    }

    [Fact]
    public void Off_offers_turning_on()
    {
        var p = TrayPresentation.For(true, new HubState(false, true, "pc"));

        Assert.Equal(TrayStatus.Off, p.Status);
        Assert.Equal("Do Not Disturb Sign — Off", p.Tooltip);
        Assert.Equal("Turn sign on", p.ToggleLabel);
        Assert.True(p.ToggleEnabled);
        Assert.True(p.ToggleTarget);
    }

    [Theory]
    [InlineData(true, "Turn sign off", false)]
    [InlineData(false, "Turn sign on", true)]
    public void Sign_unreachable_still_toggles_the_hub_state(bool on, string label, bool target)
    {
        var p = TrayPresentation.For(true, new HubState(on, false, "boot"));

        Assert.Equal(TrayStatus.SignUnreachable, p.Status);
        Assert.Equal("Do Not Disturb Sign — Sign unreachable", p.Tooltip);
        Assert.Equal(label, p.ToggleLabel);
        Assert.True(p.ToggleEnabled);
        Assert.Equal(target, p.ToggleTarget);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Tooltips_fit_the_notify_icon_limit(bool connected, bool on) =>
        Assert.True(TrayPresentation.For(connected, connected ? new HubState(on, true, "pc") : null).Tooltip.Length <= 127);
}
