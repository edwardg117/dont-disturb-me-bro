using DndTray.Device;
using DndTray.Ui;

namespace DndTray;

static class Program
{
    private static readonly TimeSpan HubRetryDelay = TimeSpan.FromSeconds(2);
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
        using var stop = new CancellationTokenSource();
        Task run;
        using (var tray = new TrayApp(hub))
        {
            run = hub.RunAsync(stop.Token);
            Application.Run(tray);
        }

        // Close the serial port before the process (and the mutex) goes away.
        stop.Cancel();
        try
        {
            run.Wait(ShutdownWait);
        }
        catch (AggregateException)
        {
        }

        instance.ReleaseMutex();
    }
}
