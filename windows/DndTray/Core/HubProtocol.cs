namespace DndTray.Core;

/// <summary>Builds commands for, and parses lines from, the USB serial hub.</summary>
public static class HubProtocol
{
    public const string Hello = "HELLO";
    public const string HelloReply = "DND-HUB 1";
    public const string Get = "GET";

    private static readonly string[] Sources = ["boot", "button", "pc", "phone"];

    public static string Set(bool on) => on ? "SET 1" : "SET 0";

    /// <summary>Parses exactly <c>STATE on=&lt;0|1&gt; link=&lt;0|1&gt; src=&lt;boot|button|pc|phone&gt;</c>, allowing a trailing <c>\r</c>.</summary>
    public static bool TryParseState(string line, out HubState state)
    {
        state = null!;
        var parts = line.TrimEnd('\r').Split(' ');
        if (parts.Length != 4 || parts[0] != "STATE")
        {
            return false;
        }

        if (!TryParseFlag(parts[1], "on=", out var on)
            || !TryParseFlag(parts[2], "link=", out var link)
            || !parts[3].StartsWith("src=", StringComparison.Ordinal))
        {
            return false;
        }

        var source = parts[3]["src=".Length..];
        if (!Sources.Contains(source))
        {
            return false;
        }

        state = new HubState(on, link, source);
        return true;
    }

    public static bool IsLog(string line) => line.StartsWith('#');

    private static bool TryParseFlag(string part, string prefix, out bool value)
    {
        value = false;
        if (part == prefix + "1")
        {
            value = true;
            return true;
        }

        return part == prefix + "0";
    }
}
