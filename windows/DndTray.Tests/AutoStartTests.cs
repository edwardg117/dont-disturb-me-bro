using DndTray.Ui;

namespace DndTray.Tests;

public class AutoStartTests
{
    /// <summary>In-memory stand-in for the Run key; the real registry is never touched by tests.</summary>
    private sealed class FakeRunKey(string? value = null) : AutoStart.IRunKey
    {
        public string? Value { get; private set; } = value;
        public int Writes { get; private set; }

        public string? Get() => Value;
        public void Set(string value) { Value = value; Writes++; }
        public void Delete() { Value = null; Writes++; }
    }

    private sealed class ThrowingRunKey : AutoStart.IRunKey
    {
        public string? Get() => throw new UnauthorizedAccessException();
        public void Set(string value) => throw new UnauthorizedAccessException();
        public void Delete() => throw new UnauthorizedAccessException();
    }

    [Fact]
    public void Value_name_is_DndSign_under_HKCU_Run()
    {
        Assert.Equal("DndSign", AutoStart.ValueName);
        Assert.Equal(@"Software\Microsoft\Windows\CurrentVersion\Run", AutoStart.RunKeyPath);
    }

    [Fact]
    public void Value_is_the_quoted_exe_path()
    {
        Assert.Equal("\"C:\\Program Files\\Dnd\\DndTray.exe\"", AutoStart.ValueFor(@"C:\Program Files\Dnd\DndTray.exe"));
    }

    [Fact]
    public void Enabled_writes_quoted_path()
    {
        var key = new FakeRunKey();
        AutoStart.Apply(true, @"C:\x\DndTray.exe", key);
        Assert.Equal("\"C:\\x\\DndTray.exe\"", key.Value);
    }

    [Fact]
    public void Enabled_with_same_value_does_not_rewrite()
    {
        var key = new FakeRunKey("\"C:\\x\\DndTray.exe\"");
        AutoStart.Apply(true, @"C:\x\DndTray.exe", key);
        Assert.Equal(0, key.Writes);
    }

    [Fact]
    public void Enabled_after_exe_moved_updates_path()
    {
        var key = new FakeRunKey("\"C:\\old\\DndTray.exe\"");
        AutoStart.Apply(true, @"C:\new\DndTray.exe", key);
        Assert.Equal("\"C:\\new\\DndTray.exe\"", key.Value);
    }

    [Fact]
    public void Disabled_removes_value()
    {
        var key = new FakeRunKey("\"C:\\x\\DndTray.exe\"");
        AutoStart.Apply(false, @"C:\x\DndTray.exe", key);
        Assert.Null(key.Value);
    }

    [Fact]
    public void Disabled_when_absent_writes_nothing()
    {
        var key = new FakeRunKey();
        AutoStart.Apply(false, @"C:\x\DndTray.exe", key);
        Assert.Equal(0, key.Writes);
    }

    [Fact]
    public void Registry_failure_does_not_throw()
    {
        AutoStart.Apply(true, @"C:\x\DndTray.exe", new ThrowingRunKey());
        AutoStart.Apply(false, @"C:\x\DndTray.exe", new ThrowingRunKey());
    }
}
