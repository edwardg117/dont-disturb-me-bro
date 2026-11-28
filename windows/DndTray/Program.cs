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
        // The follower goes through the gate so nothing it sends can land after the sleep/logoff/exit SET 0.
        // Manual toggles in TrayApp use the hub directly and are not gated.
        var gate = new SignGate(hub.SetAsync);
        var follower = new TeamsFollower(presence, gate.SendAsync, TeamsPollInterval)
        {
            Enabled = settings.FollowTeams,
            IsPaused = () => !gate.IsOpen, // status line shows "(paused)" while closed
        };
        gate.OpenChanged += _ => follower.RefreshStatus(); // add or drop "(paused)" now, not at the next poll
        var power = new PowerHandler(gate.CloseAndSignOffAsync, gate.Open, follower.ForceReapply, follower.PollOnceAsync, SignOffWait);

        // At start-up once the hub connects, and after every reconnect: re-apply Teams now, not at the next poll.
        hub.ConnectedChanged += connected =>
        {
            if (connected)
            {
                power.Handle(AppEvent.HubConnected);
            }
        };

        // Static events, raised on the ".NET System Events" thread: kept in locals so they can be removed on exit.
        // Per the runtime's SystemEvents source, PowerModes.Resume comes only from PBT_APMRESUMESUSPEND,
        // PBT_APMRESUMESTANDBY and PBT_APMRESUMECRITICAL; PBT_APMRESUMEAUTOMATIC (an unattended wake) raises nothing,
        // and Modern Standby may not deliver it either, which is why Unlock below is the safety net.
        PowerModeChangedEventHandler onPowerMode = (_, e) =>
        {
            if (PowerPolicy.FromPowerMode(e.Mode) is { } ev)
            {
                power.Handle(ev);
            }
        };

        // If the user then cancels the logoff, the gate stays closed (status "(paused)", sign off) until the next
        // unlock, resume, Follow Teams tick or app restart. Accepted: reopening here would let a late poll relight it.
        SessionEndingEventHandler onSessionEnding = (_, _) => power.Handle(AppEvent.SessionEnding);

        // Unlock reopens a gate left closed by a missed Resume or a cancelled logoff. Lock maps to nothing, and
        // with the gate already open unlock does nothing either, so a manual override survives lock and unlock.
        SessionSwitchEventHandler onSessionSwitch = (_, e) =>
        {
            if (PowerPolicy.FromSessionSwitch(e.Reason) is { } ev)
            {
                power.Handle(ev);
            }
        };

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
                if (on)
                {
                    power.Handle(AppEvent.FollowTeamsTicked); // reopen a closed gate before the follower re-applies
                }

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
            SystemEvents.SessionSwitch += onSessionSwitch;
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
                SystemEvents.SessionSwitch -= onSessionSwitch;
            }
        }

        // Exit: close the gate and turn the sign off while the port is still open (the loops are still running, so
        // the gate is what stops a late poll), then cancel the loops and close the port before the mutex goes away.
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
