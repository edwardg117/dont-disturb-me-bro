namespace DndTray.Core;

/// <summary>Turns a Microsoft Graph presence availability into whether the sign should be lit.</summary>
public static class PresenceRule
{
    private static readonly string[] LitValues = ["Busy", "BusyIdle", "DoNotDisturb"];

    /// <returns>
    /// <c>true</c> to light the sign, <c>false</c> to turn it off,
    /// or <c>null</c> when presence is unknown and the sign should be left alone.
    /// </returns>
    public static bool? ShouldLight(string? availability)
    {
        if (string.IsNullOrWhiteSpace(availability)
            || string.Equals(availability, "PresenceUnknown", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return LitValues.Contains(availability, StringComparer.OrdinalIgnoreCase);
    }
}
