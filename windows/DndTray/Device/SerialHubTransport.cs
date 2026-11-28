using System.IO.Ports;
using System.Text;

namespace DndTray.Device;

/// <summary>A hub transport over a real serial port. Thin by design: all logic lives in <see cref="HubConnection"/>.</summary>
public sealed class SerialHubTransport : IHubTransport
{
    private readonly SerialPort _port;
    private readonly StreamReader _reader;

    private SerialHubTransport(SerialPort port)
    {
        _port = port;
        _reader = new StreamReader(port.BaseStream, Encoding.ASCII, detectEncodingFromByteOrderMarks: false, bufferSize: 256, leaveOpen: true);
    }

    private static readonly TimeSpan WriteTimeout = TimeSpan.FromSeconds(1);

    /// <summary>Opens <paramref name="name"/> synchronously; throws on failure. May block if the driver hangs.</summary>
    internal static SerialHubTransport Open(string name)
    {
        var port = new SerialPort(name, 115200)
        {
            // Leave DTR/RTS low so opening the port does not reset the hub.
            DtrEnable = false,
            RtsEnable = false,
            Handshake = Handshake.None,
            NewLine = "\n",
            WriteTimeout = (int)WriteTimeout.TotalMilliseconds,
        };
        try
        {
            port.Open();
            return new SerialHubTransport(port);
        }
        catch
        {
            port.Dispose();
            throw;
        }
    }

    public Task WriteLineAsync(string line, CancellationToken ct) => Task.Run(() => _port.WriteLine(line), ct);

    public async Task<string?> ReadLineAsync(CancellationToken ct)
    {
        try
        {
            return await _reader.ReadLineAsync(ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return null; // port closed, device unplugged, driver error
        }
    }

    public void Dispose() => _port.Dispose();
}

/// <summary>Lists and opens real serial ports, giving up on an open after 1 s.</summary>
public sealed class SerialHubTransportFactory : IHubTransportFactory
{
    private readonly Func<string, IHubTransport> _open;
    private readonly TimeSpan _openTimeout;
    private readonly HashSet<string> _pending = new(StringComparer.OrdinalIgnoreCase);

    public SerialHubTransportFactory()
        : this(SerialHubTransport.Open, TimeSpan.FromSeconds(1))
    {
    }

    /// <param name="open">Opens a port synchronously, throwing on failure. Injected for tests.</param>
    internal SerialHubTransportFactory(Func<string, IHubTransport> open, TimeSpan openTimeout)
    {
        _open = open;
        _openTimeout = openTimeout;
    }

    public IReadOnlyList<string> ListPorts()
    {
        try
        {
            return SerialPort.GetPortNames().Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();
        }
        catch (Exception)
        {
            return [];
        }
    }

    public IHubTransport? TryOpen(string port)
    {
        lock (_pending)
        {
            // An earlier open on this port is still hung in the driver: don't pile another blocked thread on it.
            if (_pending.Contains(port))
            {
                return null;
            }
        }

        var open = Task.Run(() => _open(port));
        try
        {
            if (open.Wait(_openTimeout))
            {
                return open.Result;
            }
        }
        catch (Exception)
        {
            return null; // the open failed; Wait observed the exception
        }

        lock (_pending)
        {
            _pending.Add(port);
        }

        open.ContinueWith(
            t =>
            {
                lock (_pending)
                {
                    _pending.Remove(port);
                }

                if (t.IsCompletedSuccessfully)
                {
                    t.Result.Dispose();
                }
                else
                {
                    _ = t.Exception; // observe, so no UnobservedTaskException
                }
            },
            CancellationToken.None,
            TaskContinuationOptions.None,
            TaskScheduler.Default);
        return null;
    }
}
