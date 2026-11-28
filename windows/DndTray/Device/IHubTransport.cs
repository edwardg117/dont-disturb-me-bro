namespace DndTray.Device;

/// <summary>A line-oriented connection to one serial port.</summary>
public interface IHubTransport : IDisposable
{
    Task WriteLineAsync(string line, CancellationToken ct);

    /// <summary>Reads the next line, or returns null when the device is gone.</summary>
    Task<string?> ReadLineAsync(CancellationToken ct);
}

/// <summary>Lists serial ports and opens them.</summary>
public interface IHubTransportFactory
{
    IReadOnlyList<string> ListPorts();

    /// <summary>Opens the port, or returns null on any failure (busy, access denied, device gone).</summary>
    IHubTransport? TryOpen(string port);
}
