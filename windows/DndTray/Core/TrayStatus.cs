namespace DndTray.Core;

public enum TrayStatus { HubMissing, SignUnreachable, On, Off }

/// <summary>Decides what the tray icon should show from the hub connection and its last state.</summary>
public static class TrayStatusRule
{
    public static TrayStatus From(bool hubConnected, HubState? state)
    {
        if (!hubConnected || state is null)
        {
            return TrayStatus.HubMissing;
        }

        if (!state.LinkHealthy)
        {
            return TrayStatus.SignUnreachable;
        }

        return state.On ? TrayStatus.On : TrayStatus.Off;
    }
}
