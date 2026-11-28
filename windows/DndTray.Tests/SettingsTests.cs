using DndTray.Core;

namespace DndTray.Tests;

public sealed class SettingsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "DndSignTests-" + Guid.NewGuid());

    private string PathIn(params string[] parts) => Path.Combine([_dir, .. parts]);

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    [Fact]
    public void Round_trip()
    {
        var path = PathIn("settings.json");
        new Settings { FollowTeams = false, StartWithWindows = false }.Save(path);

        var loaded = Settings.Load(path);

        Assert.False(loaded.FollowTeams);
        Assert.False(loaded.StartWithWindows);
    }

    [Fact]
    public void Round_trip_mixed_values()
    {
        var path = PathIn("settings.json");
        new Settings { FollowTeams = true, StartWithWindows = false }.Save(path);

        var loaded = Settings.Load(path);

        Assert.True(loaded.FollowTeams);
        Assert.False(loaded.StartWithWindows);
    }

    [Fact]
    public void Missing_file_gives_defaults()
    {
        var loaded = Settings.Load(PathIn("nope", "settings.json"));
        Assert.True(loaded.FollowTeams);
        Assert.True(loaded.StartWithWindows);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("""{ "FollowTeams": "yes" }""")]
    [InlineData("""{ "FollowTeams": false""")] // truncated mid-write
    public void Corrupt_file_gives_defaults_without_throwing(string content)
    {
        var path = PathIn("settings.json");
        Directory.CreateDirectory(_dir);
        File.WriteAllText(path, content);

        var loaded = Settings.Load(path);

        Assert.True(loaded.FollowTeams);
        Assert.True(loaded.StartWithWindows);
    }

    [Fact]
    public void Missing_property_keeps_its_default()
    {
        var path = PathIn("settings.json");
        Directory.CreateDirectory(_dir);
        File.WriteAllText(path, """{ "FollowTeams": false }""");

        var loaded = Settings.Load(path);

        Assert.False(loaded.FollowTeams);
        Assert.True(loaded.StartWithWindows);
    }

    [Fact]
    public void Save_creates_the_directory_and_overwrites()
    {
        var path = PathIn("a", "b", "settings.json");
        new Settings { FollowTeams = false }.Save(path);
        new Settings { FollowTeams = true, StartWithWindows = false }.Save(path);

        var loaded = Settings.Load(path);

        Assert.True(loaded.FollowTeams);
        Assert.False(loaded.StartWithWindows);
        Assert.Equal(["settings.json"], Directory.GetFiles(PathIn("a", "b")).Select(Path.GetFileName));
    }

    [Fact]
    public void Leftover_temp_file_from_a_crash_does_not_affect_load_or_save()
    {
        var path = PathIn("settings.json");
        new Settings { FollowTeams = false }.Save(path);
        File.WriteAllText(path + ".tmp", "garbage from a crash");

        Assert.False(Settings.Load(path).FollowTeams);

        new Settings { StartWithWindows = false }.Save(path);
        Assert.False(Settings.Load(path).StartWithWindows);
    }
}
