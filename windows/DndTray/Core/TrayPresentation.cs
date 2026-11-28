namespace DndTray.Core;

/// <summary>What the tray shows for a hub connection and its last state, and what a toggle would send.</summary>
/// <param name="ToggleTarget">The value a toggle sends (<c>SET</c>), or <c>null</c> when toggling does nothing.</param>
public sealed record TrayPresentation(TrayStatus Status, string Tooltip, string ToggleLabel, bool ToggleEnabled, bool? ToggleTarget)
{
    private const string AppName = "Do Not Disturb Sign";

    public static TrayPresentation For(bool hubConnected, HubState? state)
    {
        var status = TrayStatusRule.From(hubConnected, state);
        if (status == TrayStatus.HubMissing)
        {
            return new TrayPresentation(status, TooltipFor(status), "Turn sign on", ToggleEnabled: false, ToggleTarget: null);
        }

        // Connected with a state: the hub accepts SET even when the sign is unreachable.
        var on = state!.On;
        return new TrayPresentation(status, TooltipFor(status), on ? "Turn sign off" : "Turn sign on", ToggleEnabled: true, ToggleTarget: !on);
    }

    private static string TooltipFor(TrayStatus status) => status switch
    {
        TrayStatus.On => $"{AppName} — On",
        TrayStatus.Off => $"{AppName} — Off",
        TrayStatus.SignUnreachable => $"{AppName} — Sign unreachable",
        _ => $"{AppName} — Button hub not connected",
    };
}
