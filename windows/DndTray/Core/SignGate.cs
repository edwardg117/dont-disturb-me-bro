namespace DndTray.Core;

/// <summary>
/// Sits between the Teams follower and the hub so that once the PC is going to sleep, logging off or the app is
/// exiting, the sign reliably ends up off: <see cref="CloseAndSignOffAsync"/> lets a send that already passed the
/// gate finish first, then sends off, and no follower send can start after it until <see cref="Open"/>.
/// Manual toggles from the tray do not go through the gate.
/// </summary>
public sealed class SignGate
{
    private readonly Func<bool, Task<bool>> _inner;
    private readonly SemaphoreSlim _lock = new(1, 1); // orders follower sends against the sign-off
    private int _closed; // 1 = closed; read with Volatile, changed with Interlocked

    public SignGate(Func<bool, Task<bool>> inner)
    {
        _inner = inner;
    }

    public bool IsOpen => !IsClosed;

    private bool IsClosed => Volatile.Read(ref _closed) == 1;

    /// <summary>
    /// The follower's setter. Returns false without sending while closed (the follower then retries on a later
    /// poll). Never throws.
    /// </summary>
    public async Task<bool> SendAsync(bool on)
    {
        if (IsClosed)
        {
            return false;
        }

        await _lock.WaitAsync().ConfigureAwait(false);
        try
        {
            // Checked again under the lock: a sign-off may have closed the gate while this send was waiting.
            return !IsClosed && await _inner(on).ConfigureAwait(false);
        }
        catch (Exception)
        {
            return false;
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>
    /// Closes the gate at once (so it stays closed even if the caller stops waiting), then sends off after any
    /// send in progress. Never throws.
    /// </summary>
    public async Task<bool> CloseAndSignOffAsync()
    {
        if (SetClosed(true))
        {
            RaiseOpenChanged(false);
        }

        await _lock.WaitAsync().ConfigureAwait(false);
        try
        {
            return await _inner(false).ConfigureAwait(false);
        }
        catch (Exception)
        {
            return false;
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>Lets follower sends through again. Returns true if the gate was closed; opening an open gate is a no-op.</summary>
    public bool Open()
    {
        if (!SetClosed(false))
        {
            return false;
        }

        RaiseOpenChanged(true);
        return true;
    }

    /// <summary>Raised (on the caller's thread) with the new state each time the gate actually opens or closes.</summary>
    public event Action<bool>? OpenChanged;

    /// <summary>Sets the flag atomically; true if it changed.</summary>
    private bool SetClosed(bool closed)
    {
        var value = closed ? 1 : 0;
        return Interlocked.Exchange(ref _closed, value) != value;
    }

    private void RaiseOpenChanged(bool open)
    {
        try
        {
            OpenChanged?.Invoke(open);
        }
        catch (Exception)
        {
            // A status-line subscriber must never break the gate.
        }
    }
}
