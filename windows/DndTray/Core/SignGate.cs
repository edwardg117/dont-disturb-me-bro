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
    private volatile bool _closed;

    public SignGate(Func<bool, Task<bool>> inner)
    {
        _inner = inner;
    }

    public bool IsOpen => !_closed;

    /// <summary>
    /// The follower's setter. Returns false without sending while closed (the follower then retries on a later
    /// poll). Never throws.
    /// </summary>
    public async Task<bool> SendAsync(bool on)
    {
        if (_closed)
        {
            return false;
        }

        await _lock.WaitAsync().ConfigureAwait(false);
        try
        {
            // Checked again under the lock: a sign-off may have closed the gate while this send was waiting.
            return !_closed && await _inner(on).ConfigureAwait(false);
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
        _closed = true;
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

    /// <summary>Lets follower sends through again (on resume).</summary>
    public void Open() => _closed = false;
}
