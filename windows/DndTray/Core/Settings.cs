using System.Text.Json;

namespace DndTray.Core;

/// <summary>
/// The two per-user settings, stored as JSON (production path <c>%AppData%\DndSign\settings.json</c>).
/// A missing, unreadable or corrupt file gives the defaults.
/// </summary>
public sealed class Settings
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public bool FollowTeams { get; set; } = true;

    public bool StartWithWindows { get; set; } = true;

    public static string DefaultPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DndSign", "settings.json");

    /// <summary>Never throws.</summary>
    public static Settings Load(string path)
    {
        try
        {
            return JsonSerializer.Deserialize<Settings>(File.ReadAllText(path), Json) ?? new Settings();
        }
        catch (Exception)
        {
            return new Settings();
        }
    }

    /// <summary>
    /// Creates the directory, writes a temp file next to <paramref name="path"/> and then replaces it, so a crash
    /// mid-write leaves the previous file intact (at worst a stray <c>.tmp</c>, which is ignored and overwritten).
    /// Throws on I/O failure.
    /// </summary>
    public void Save(string path)
    {
        var full = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        var temp = full + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(this, Json));
        File.Move(temp, full, overwrite: true);
    }
}
