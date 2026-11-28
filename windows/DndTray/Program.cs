using DndTray.Device;
using DndTray.Teams;
using DndTray.Ui;

namespace DndTray;

static class Program
{
    private static readonly TimeSpan HubRetryDelay = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan TeamsPollInterval = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan ShutdownWait = TimeSpan.FromSeconds(3);

    [STAThread]
    static void Main()
    {
        using var instance = new Mutex(initiallyOwned: true, "DndSign.SingleInstance", out var first);
        if (!first)
        {
            return; // another copy is already in the tray
        }

        ApplicationConfiguration.Initialize();

        var hub = new HubConnection(new SerialHubTransportFactory(), HubRetryDelay);
        var (clientId, tenantId) = PresenceClient.LoadIds(Path.Combine(AppContext.BaseDirectory, "appsettings.json"));
        var presence = new PresenceClient(clientId, tenantId);
        var follower = new TeamsFollower(presence, hub.SetAsync, TeamsPollInterval);
        hub.ConnectedChanged += connected =>
        {
            if (connected)
            {
                follower.ForceReapply();
            }
        };

        using var stop = new CancellationTokenSource();
        Task run;
        Task teams;
        using (var tray = new TrayApp(hub))
        {
            follower.StatusText += tray.SetTeamsStatusText; // marshals to the UI thread itself
            tray.FollowTeamsChanged += on => follower.Enabled = on;
            tray.SignInRequested += () => _ = SignInAsync(presence, follower);

            run = hub.RunAsync(stop.Token);
            teams = follower.RunAsync(stop.Token);
            Application.Run(tray);
        }

        // Close the serial port before the process (and the mutex) goes away.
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

    /// <summary>Runs off the UI thread; both calls report failure without throwing.</summary>
    private static Task SignInAsync(PresenceClient presence, TeamsFollower follower) => Task.Run(async () =>
    {
        await presence.SignInInteractiveAsync().ConfigureAwait(false);
        await follower.PollOnceAsync().ConfigureAwait(false);
    });
}
