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

    /// <summary>Opens <paramref name="name"/>, or returns null on any failure or if opening takes longer than <paramref name="timeout"/> (also the write timeout).</summary>
    internal static SerialHubTransport? TryOpen(string name, TimeSpan timeout)
    {
        SerialPort port;
        try
        {
            port = new SerialPort(name, 115200)
            {
                // Leave DTR/RTS low so opening the port does not reset the hub.
                DtrEnable = false,
                RtsEnable = false,
                NewLine = "\n",
                WriteTimeout = (int)timeout.TotalMilliseconds,
            };
        }
        catch (Exception)
        {
            return null;
        }

        var open = Task.Run(port.Open);
        try
        {
            if (!open.Wait(timeout))
            {
                // Some drivers hang in Open; give up and clean up whenever it finishes.
                open.ContinueWith(_ => port.Dispose(), TaskScheduler.Default);
                return null;
            }

            return new SerialHubTransport(port);
        }
        catch (Exception)
        {
            port.Dispose();
            return null;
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

/// <summary>Lists and opens real serial ports.</summary>
public sealed class SerialHubTransportFactory : IHubTransportFactory
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(1);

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

    public IHubTransport? TryOpen(string port) => SerialHubTransport.TryOpen(port, Timeout);
}
