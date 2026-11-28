using DndTray.Core;

namespace DndTray.Tests;

public class TrayStatusTests
{
    [Fact]
    public void Not_connected_is_hub_missing() =>
        Assert.Equal(TrayStatus.HubMissing, TrayStatusRule.From(false, new HubState(true, true, "pc")));

    [Fact]
    public void Connected_without_state_is_hub_missing() =>
        Assert.Equal(TrayStatus.HubMissing, TrayStatusRule.From(true, null));

    [Fact]
    public void Link_down_is_sign_unreachable() =>
        Assert.Equal(TrayStatus.SignUnreachable, TrayStatusRule.From(true, new HubState(false, false, "boot")));

    [Fact]
    public void Link_down_while_on_is_sign_unreachable() =>
        Assert.Equal(TrayStatus.SignUnreachable, TrayStatusRule.From(true, new HubState(true, false, "pc")));

    [Fact]
    public void Healthy_and_on_is_on() =>
        Assert.Equal(TrayStatus.On, TrayStatusRule.From(true, new HubState(true, true, "button")));

    [Fact]
    public void Healthy_and_off_is_off() =>
        Assert.Equal(TrayStatus.Off, TrayStatusRule.From(true, new HubState(false, true, "phone")));
}
