using Microsoft.Win32;

namespace DndTray.Ui;

/// <summary>
/// Starts the app with Windows through the value <c>DndSign</c> under <c>HKCU\Software\Microsoft\Windows\CurrentVersion\Run</c>.
/// Touches nothing else in the registry. Never throws.
/// </summary>
public static class AutoStart
{
    internal const string ValueName = "DndSign";
    internal const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";

    /// <summary>
    /// Writes the quoted exe path when enabled; removes the value when disabled. Does nothing in Debug builds, so
    /// developer runs from <c>bin\Debug</c> never register a start-up entry (the menu tick is still saved).
    /// </summary>
    public static void Apply(bool enabled, string exePath)
    {
#if !DEBUG
        Apply(enabled, exePath, new RegistryRunKey());
#endif
    }

    /// <summary>The Run value for <paramref name="exePath"/>: the path in quotes, so spaces are safe.</summary>
    internal static string ValueFor(string exePath) => "\"" + exePath + "\"";

    /// <summary>The decision, separated from the registry so it can be tested. Writes only when something changes.</summary>
    internal static void Apply(bool enabled, string exePath, IRunKey key)
    {
        try
        {
            var current = key.Get();
            if (enabled)
            {
                var wanted = ValueFor(exePath);
                if (current != wanted)
                {
                    key.Set(wanted);
                }
            }
            else if (current is not null)
            {
                key.Delete();
            }
        }
        catch (Exception)
        {
            // Policy or permissions: the app still runs, it just will not start by itself.
        }
    }

    /// <summary>The <c>DndSign</c> value under the Run key.</summary>
    internal interface IRunKey
    {
        string? Get();
        void Set(string value);
        void Delete();
    }

    private sealed class RegistryRunKey : IRunKey
    {
        public string? Get()
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            return key?.GetValue(ValueName) as string;
        }

        public void Set(string value)
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true)
                ?? throw new InvalidOperationException("Run key missing");
            key.SetValue(ValueName, value, RegistryValueKind.String);
        }

        public void Delete()
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
            key?.DeleteValue(ValueName, throwOnMissingValue: false);
        }
    }
}
