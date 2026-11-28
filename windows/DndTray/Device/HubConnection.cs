using DndTray.Core;

namespace DndTray.Device;

/// <summary>
/// Finds the hub among the serial ports, keeps reading its state, and rescans after it disappears.
/// Events are raised on a worker thread.
/// </summary>
public sealed class HubConnection
{
    private static readonly TimeSpan DefaultHandshakeTimeout = TimeSpan.FromSeconds(1);

    private readonly IHubTransportFactory _factory;
    private readonly TimeSpan _retryDelay;
    private readonly TimeSpan _handshakeTimeout;

    // Serialises writes, and disposal against writes, on the connected transport.
    private readonly SemaphoreSlim _writeLock = new(1, 1);

    private volatile IHubTransport? _transport;
    private volatile HubState? _lastState;

    public HubConnection(IHubTransportFactory factory, TimeSpan retryDelay)
        : this(factory, retryDelay, DefaultHandshakeTimeout)
    {
    }

    public HubConnection(IHubTransportFactory factory, TimeSpan retryDelay, TimeSpan handshakeTimeout)
    {
        _factory = factory;
        _retryDelay = retryDelay;
        _handshakeTimeout = handshakeTimeout;
    }

    public event Action<bool>? ConnectedChanged;

    public event Action<HubState>? StateReceived;

    public bool IsConnected => _transport is not null;

    public HubState? LastState => _lastState;

    /// <summary>Scans, connects and reads until <paramref name="ct"/> is cancelled, then completes normally.</summary>
    public Task RunAsync(CancellationToken ct) => Task.Run(() => ScanLoopAsync(ct), CancellationToken.None);

    private async Task ScanLoopAsync(CancellationToken ct)
    {
        try
        {
            while (true)
            {
                foreach (var port in _factory.ListPorts())
                {
                    ct.ThrowIfCancellationRequested();
                    var transport = _factory.TryOpen(port);
                    if (transport is null)
                    {
                        continue;
                    }

                    bool isHub;
                    try
                    {
                        isHub = await HandshakeAsync(transport, ct);
                    }
                    catch
                    {
                        transport.Dispose();
                        throw;
                    }

                    if (!isHub)
                    {
                        transport.Dispose();
                        continue;
                    }

                    await RunConnectedAsync(transport, ct);
                    break;
                }

                await Task.Delay(_retryDelay, ct);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
    }

    /// <summary>Sends <c>SET</c>; returns false without throwing when not connected or the write fails.</summary>
    public async Task<bool> SetAsync(bool on)
    {
        var transport = _transport;
        if (transport is null)
        {
            return false;
        }

        try
        {
            return await WriteAsync(transport, HubProtocol.Set(on), CancellationToken.None);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return false;
        }
    }

    private async Task<bool> HandshakeAsync(IHubTransport transport, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(_handshakeTimeout);
        try
        {
            // WaitAsync abandons a transport that ignores cancellation; the caller disposes it.
            await transport.WriteLineAsync(HubProtocol.Hello, timeout.Token).WaitAsync(timeout.Token);
            while (true)
            {
                var line = await transport.ReadLineAsync(timeout.Token).WaitAsync(timeout.Token);
                if (line is null)
                {
                    return false;
                }

                line = line.TrimEnd('\r');
                if (!HubProtocol.IsLog(line))
                {
                    return line == HubProtocol.HelloReply;
                }
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return false; // handshake timed out
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return false; // device failed mid-handshake
        }
    }

    private async Task RunConnectedAsync(IHubTransport transport, CancellationToken ct)
    {
        _transport = transport;
        try
        {
            ConnectedChanged?.Invoke(true);
            await WriteAsync(transport, HubProtocol.Get, ct);
            while (true)
            {
                var line = await transport.ReadLineAsync(ct).WaitAsync(ct);
                if (line is null)
                {
                    break;
                }

                if (HubProtocol.TryParseState(line, out var state))
                {
                    _lastState = state;
                    StateReceived?.Invoke(state);
                }
            }
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // Device gone: fall through to disconnect and rescan.
        }
        finally
        {
            _transport = null;
            _lastState = null;

            // Wait for any in-flight SetAsync write so the transport is never disposed under it.
            await _writeLock.WaitAsync(CancellationToken.None);
            try
            {
                transport.Dispose();
            }
            finally
            {
                _writeLock.Release();
            }

            ConnectedChanged?.Invoke(false);
        }
    }

    /// <summary>Writes under the lock; returns false if <paramref name="transport"/> is no longer the connected one.</summary>
    private async Task<bool> WriteAsync(IHubTransport transport, string line, CancellationToken ct)
    {
        await _writeLock.WaitAsync(ct);
        try
        {
            if (!ReferenceEquals(_transport, transport))
            {
                return false;
            }

            await transport.WriteLineAsync(line, ct);
            return true;
        }
        finally
        {
            _writeLock.Release();
        }
    }
}
