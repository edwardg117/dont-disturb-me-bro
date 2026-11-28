using DndTray.Core;
using DndTray.Device;
using DndTray.Teams;
using DndTray.Ui;
using Microsoft.Win32;

namespace DndTray;

static class Program
{
    private static readonly TimeSpan HubRetryDelay = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan TeamsPollInterval = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan ShutdownWait = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan SignOffWait = TimeSpan.FromSeconds(1);

    [STAThread]
    static void Main()
    {
        using var instance = new Mutex(initiallyOwned: true, "DndSign.SingleInstance", out var first);
        if (!first)
        {
            return; // another copy is already in the tray
        }

        ApplicationConfiguration.Initialize();

        var settingsPath = Settings.DefaultPath;
        var settings = Settings.Load(settingsPath);
        ApplyAutoStart(settings.StartWithWindows);

        var hub = new HubConnection(new SerialHubTransportFactory(), HubRetryDelay);
        var (clientId, tenantId) = PresenceClient.LoadIds(Path.Combine(AppContext.BaseDirectory, "appsettings.json"));
        var presence = new PresenceClient(clientId, tenantId);
        var follower = new TeamsFollower(presence, hub.SetAsync, TeamsPollInterval) { Enabled = settings.FollowTeams };
        var power = new PowerHandler(() => hub.SetAsync(false), follower.ForceReapply, follower.PollOnceAsync, SignOffWait);

        // At start-up once the hub connects, and after every reconnect: re-apply Teams now, not at the next poll.
        hub.ConnectedChanged += connected =>
        {
            if (connected)
            {
                power.Handle(AppEvent.HubConnected);
            }
        };

        // Static events: kept in locals so they can be removed on the way out. Locking the PC is not subscribed.
        PowerModeChangedEventHandler onPowerMode = (_, e) =>
        {
            if (PowerPolicy.FromPowerMode(e.Mode) is { } ev)
            {
                power.Handle(ev);
            }
        };
        SessionEndingEventHandler onSessionEnding = (_, _) => power.Handle(AppEvent.SessionEnding);

        using var stop = new CancellationTokenSource();
        Task run;
        Task teams;
        using (var tray = new TrayApp(hub))
        {
            tray.SetFollowTeams(settings.FollowTeams);
            tray.SetStartWithWindows(settings.StartWithWindows);

            // Both raised on the UI thread, so two quick clicks save one after the other.
            tray.FollowTeamsChanged += on =>
            {
                follower.Enabled = on;
                settings.FollowTeams = on;
                Save(settings, settingsPath);
            };
            tray.StartWithWindowsChanged += on =>
            {
                settings.StartWithWindows = on;
                Save(settings, settingsPath);
                ApplyAutoStart(on);
            };

            follower.StatusText += tray.SetTeamsStatusText; // marshals to the UI thread itself
            tray.SignInRequested += () => _ = SignInAsync(presence, follower);

            SystemEvents.PowerModeChanged += onPowerMode;
            SystemEvents.SessionEnding += onSessionEnding;
            try
            {
                run = hub.RunAsync(stop.Token);
                teams = follower.RunAsync(stop.Token);
                Application.Run(tray);
            }
            finally
            {
                SystemEvents.PowerModeChanged -= onPowerMode;
                SystemEvents.SessionEnding -= onSessionEnding;
            }
        }

        // Exit: turn the sign off while the port is still open, then close the port before the mutex goes away.
        power.Handle(AppEvent.Exit);
        stop.Cancel();
        try
        {
            Task.WaitAll([run, teams], ShutdownWait);
        }
        catch (AggregateException)
        {
        }

        instance.ReleaseMutex();
    }

    private static void ApplyAutoStart(bool enabled)
    {
        if (Environment.ProcessPath is { } exe)
        {
            AutoStart.Apply(enabled, exe);
        }
    }

    private static void Save(Settings settings, string path)
    {
        try
        {
            settings.Save(path);
        }
        catch (Exception)
        {
            // Disk full or folder locked: the tick still applies for this run.
        }
    }

    /// <summary>Runs off the UI thread; both calls report failure without throwing.</summary>
    private static Task SignInAsync(PresenceClient presence, TeamsFollower follower) => Task.Run(async () =>
    {
        await presence.SignInInteractiveAsync().ConfigureAwait(false);
        await follower.PollOnceAsync().ConfigureAwait(false);
    });
}
