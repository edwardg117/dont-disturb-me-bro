using DndTray.Core;

namespace DndTray.Teams;

/// <summary>
/// Polls Teams presence and drives the sign through <see cref="PresenceRule"/> and an <see cref="EdgeTrigger"/>,
/// so a command is sent only when the Teams-derived state changes (or after <see cref="ForceReapply"/>).
/// Never throws from a poll; <see cref="StatusText"/> may be raised on a worker thread.
/// </summary>
public sealed class TeamsFollower
{
    private readonly IPresenceSource _source;
    private readonly Func<bool, Task<bool>> _setSign;
    private readonly TimeSpan _interval;

    private readonly SemaphoreSlim _pollLock = new(1, 1); // one poll at a time
    private readonly object _gate = new(); // guards _edge and _enabled
    private readonly EdgeTrigger _edge = new();
    private bool _enabled = true;
    private PresenceResult? _lastResult; // for RefreshStatus

    public TeamsFollower(IPresenceSource src, Func<bool, Task<bool>> setSign, TimeSpan interval)
    {
        _source = src;
        _setSign = setSign;
        _interval = interval;
    }

    /// <summary>Raised with the whole status line, e.g. <c>Teams: Busy</c>.</summary>
    public event Action<string>? StatusText;

    /// <summary>True while the sign is not being commanded (the sign gate is closed); shown in the status line.</summary>
    public Func<bool> IsPaused { get; set; } = () => false;

    private bool Paused()
    {
        try
        {
            return IsPaused();
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>When false, presence is still read but the sign is never commanded. Turning it on re-applies.</summary>
    public bool Enabled
    {
        get { lock (_gate) return _enabled; }
        set
        {
            lock (_gate)
            {
                if (value && !_enabled)
                {
                    _edge.Reset();
                }

                _enabled = value;
            }
        }
    }

    /// <summary>Makes the next poll send the current Teams state even if it has not changed.</summary>
    public void ForceReapply()
    {
        lock (_gate)
        {
            _edge.Reset();
        }
    }

    /// <summary>Polls now and then every interval until <paramref name="ct"/> is cancelled; then completes normally.</summary>
    public Task RunAsync(CancellationToken ct) => Task.Run(async () =>
    {
        try
        {
            while (true)
            {
                await PollOnceAsync(ct).ConfigureAwait(false);
                await Task.Delay(_interval, ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
    }, CancellationToken.None);

    /// <summary>One poll; waits for any poll already running. Never throws.</summary>
    public Task PollOnceAsync() => PollOnceAsync(CancellationToken.None);

    private async Task PollOnceAsync(CancellationToken ct)
    {
        try
        {
            await _pollLock.WaitAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        try
        {
            PresenceResult result;
            try
            {
                result = await _source.GetAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return; // shutting down
            }
            catch (Exception)
            {
                result = new PresenceResult(PresenceOutcome.Error, null);
            }

            lock (_gate)
            {
                _lastResult = result;
            }

            RaiseStatus(StatusFor(result, Paused()));
            if (result.Outcome != PresenceOutcome.Ok)
            {
                return; // leave the sign as it is
            }

            var light = PresenceRule.ShouldLight(result.Availability);
            if (light is null)
            {
                return;
            }

            bool? send;
            lock (_gate)
            {
                send = _edge.Update(light.Value);
                if (!_enabled)
                {
                    send = null;
                }
            }

            // Last look before commanding the sign: Follow Teams may have been unticked while this poll ran.
            if (send is null || !Enabled)
            {
                return;
            }

            bool sent;
            try
            {
                sent = await _setSign(send.Value).ConfigureAwait(false);
            }
            catch (Exception)
            {
                sent = false;
            }

            if (!sent)
            {
                ForceReapply(); // hub missing: retry on the next poll
            }
        }
        finally
        {
            _pollLock.Release();
        }
    }

    /// <summary>
    /// Re-raises <see cref="StatusText"/> for the last read with the current <see cref="IsPaused"/>, e.g. right after
    /// the gate reopens. Does nothing before the first read.
    /// </summary>
    public void RefreshStatus()
    {
        PresenceResult? last;
        lock (_gate)
        {
            last = _lastResult;
        }

        if (last is not null)
        {
            RaiseStatus(StatusFor(last, Paused()));
        }
    }

    /// <summary>The status line; an availability gets <c> (paused)</c> while the sign is not being commanded.</summary>
    internal static string StatusFor(PresenceResult result, bool paused) => result.Outcome switch
    {
        PresenceOutcome.Ok when !string.IsNullOrWhiteSpace(result.Availability) =>
            "Teams: " + Spaced(result.Availability) + (paused ? " (paused)" : ""),
        PresenceOutcome.NotSignedIn => "Teams: not signed in",
        PresenceOutcome.NotConfigured => "Teams: not set up",
        _ => "Teams: unavailable",
    };

    /// <summary>Graph's multi-word availability values, spelled out; anything else is shown as-is.</summary>
    private static string Spaced(string availability) => availability switch
    {
        "DoNotDisturb" => "Do Not Disturb",
        "BeRightBack" => "Be Right Back",
        "BusyIdle" => "Busy Idle",
        "AvailableIdle" => "Available Idle",
        "PresenceUnknown" => "Presence Unknown",
        _ => availability,
    };

    /// <summary>Invokes each handler separately so a faulting subscriber cannot break polling.</summary>
    private void RaiseStatus(string text)
    {
        var handlers = StatusText;
        if (handlers is null)
        {
            return;
        }

        foreach (var handler in handlers.GetInvocationList().Cast<Action<string>>())
        {
            try
            {
                handler(text);
            }
            catch (Exception)
            {
            }
        }
    }
}
