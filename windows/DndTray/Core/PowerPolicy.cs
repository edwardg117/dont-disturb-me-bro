using Microsoft.Win32;

namespace DndTray.Core;

/// <summary>Things that happen to the app that the sign must react to.</summary>
public enum AppEvent { Suspend, Resume, SessionEnding, Exit, HubConnected }

public enum PowerAction
{
    /// <summary>Send <c>SET 0</c>, waiting a bounded time.</summary>
    SignOff,

    /// <summary>Make the next Teams poll send its state even if unchanged.</summary>
    ReapplyTeams,

    /// <summary>Poll Teams now instead of at the next interval; not waited for.</summary>
    PollTeams,
}

/// <summary>Which actions each event triggers, in order. Locking the PC is deliberately not an event.</summary>
public static class PowerPolicy
{
    public static IReadOnlyList<PowerAction> ActionsFor(AppEvent e) => e switch
    {
        AppEvent.Suspend or AppEvent.SessionEnding or AppEvent.Exit => [PowerAction.SignOff],
        AppEvent.Resume or AppEvent.HubConnected => [PowerAction.ReapplyTeams, PowerAction.PollTeams],
        _ => [],
    };

    /// <summary>Suspend and Resume matter; battery status changes do not.</summary>
    public static AppEvent? FromPowerMode(PowerModes mode) => mode switch
    {
        PowerModes.Suspend => AppEvent.Suspend,
        PowerModes.Resume => AppEvent.Resume,
        _ => null,
    };
}

/// <summary>
/// Carries out <see cref="PowerPolicy"/>. <see cref="Handle"/> may be called on any thread (including the UI thread
/// or a SystemEvents thread), never throws, blocks for at most the sign-off wait, and never waits for a poll.
/// </summary>
public sealed class PowerHandler
{
    private readonly Func<Task<bool>> _signOff;
    private readonly Action _reapply;
    private readonly Func<Task> _poll;
    private readonly TimeSpan _signOffWait;

    public PowerHandler(Func<Task<bool>> signOff, Action reapply, Func<Task> poll, TimeSpan signOffWait)
    {
        _signOff = signOff;
        _reapply = reapply;
        _poll = poll;
        _signOffWait = signOffWait;
    }

    public void Handle(AppEvent e)
    {
        foreach (var action in PowerPolicy.ActionsFor(e))
        {
            try
            {
                switch (action)
                {
                    case PowerAction.SignOff:
                        // On the thread pool, so nothing in it can need the (possibly blocked) caller's thread.
                        Task.Run(_signOff).Wait(_signOffWait);
                        break;
                    case PowerAction.ReapplyTeams:
                        _reapply();
                        break;
                    case PowerAction.PollTeams:
                        _ = Task.Run(_poll);
                        break;
                }
            }
            catch (Exception)
            {
                // A faulted sign-off or a throwing callback must never escape onto a SystemEvents thread.
            }
        }
    }
}
