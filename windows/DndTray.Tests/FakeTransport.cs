using System.Collections.Concurrent;
using System.Threading.Channels;
using DndTray.Device;

namespace DndTray.Tests;

/// <summary>An in-memory transport. Replies to written lines come from a scripted responder; <see cref="Unplug"/> makes it vanish.</summary>
public sealed class FakeTransport : IHubTransport
{
    private readonly Channel<string> _incoming = Channel.CreateUnbounded<string>();
    private readonly Func<string, IEnumerable<string>> _responder;
    private volatile bool _gone;

    public FakeTransport(string port, Func<string, IEnumerable<string>> responder)
    {
        Port = port;
        _responder = responder;
    }

    public string Port { get; }

    public ConcurrentQueue<string> Written { get; } = new();

    public bool Disposed { get; private set; }

    /// <summary>A line whose write never completes and ignores cancellation, like a wedged driver.</summary>
    public string? HangOnWrite { get; set; }

    /// <summary>Never answers anything.</summary>
    public static Func<string, IEnumerable<string>> Silent => _ => [];

    /// <summary>Answers every line with the same reply.</summary>
    public static Func<string, IEnumerable<string>> AlwaysReplies(string reply) => _ => [reply];

    /// <summary>Behaves like the hub: logs noise, answers HELLO, reports state on GET and SET.</summary>
    public static Func<string, IEnumerable<string>> Hub(string src = "pc") => line => line switch
    {
        "HELLO" => ["# hub booted", "DND-HUB 1"],
        "GET" => ["# get", $"STATE on=0 link=1 src={src}"],
        "SET 1" => ["STATE on=1 link=1 src=pc"],
        "SET 0" => ["STATE on=0 link=1 src=pc"],
        _ => ["ERR"],
    };

    /// <summary>Delivers a line as if the device sent it unprompted.</summary>
    public void Push(string line) => _incoming.Writer.TryWrite(line);

    /// <summary>Simulates the cable being pulled: pending and future reads return null, writes throw.</summary>
    public void Unplug()
    {
        _gone = true;
        _incoming.Writer.TryComplete();
    }

    public Task WriteLineAsync(string line, CancellationToken ct)
    {
        if (_gone || Disposed)
        {
            throw new IOException("device gone");
        }

        Written.Enqueue(line);
        if (line == HangOnWrite)
        {
            return new TaskCompletionSource().Task;
        }

        foreach (var reply in _responder(line))
        {
            _incoming.Writer.TryWrite(reply);
        }

        return Task.CompletedTask;
    }

    public async Task<string?> ReadLineAsync(CancellationToken ct)
    {
        try
        {
            return await _incoming.Reader.ReadAsync(ct);
        }
        catch (ChannelClosedException)
        {
            return null;
        }
    }

    public void Dispose()
    {
        Disposed = true;
        _incoming.Writer.TryComplete();
    }
}

/// <summary>Hands out <see cref="FakeTransport"/>s for whichever ports are currently "plugged in".</summary>
public sealed class FakeTransportFactory : IHubTransportFactory
{
    private readonly object _gate = new();
    private readonly Dictionary<string, Func<string, IEnumerable<string>>> _ports = new();
    private readonly List<FakeTransport> _opened = new();

    public void Plug(string port, Func<string, IEnumerable<string>> responder)
    {
        lock (_gate)
        {
            _ports[port] = responder;
        }
    }

    /// <summary>Removes the port from the listing and unplugs any transport open on it.</summary>
    public void Unplug(string port)
    {
        lock (_gate)
        {
            _ports.Remove(port);
            foreach (var t in _opened.Where(t => t.Port == port))
            {
                t.Unplug();
            }
        }
    }

    public IReadOnlyList<FakeTransport> Opened(string port)
    {
        lock (_gate)
        {
            return _opened.Where(t => t.Port == port).ToList();
        }
    }

    public IReadOnlyList<string> ListPorts()
    {
        lock (_gate)
        {
            return _ports.Keys.Order(StringComparer.Ordinal).ToList();
        }
    }

    public IHubTransport? TryOpen(string port)
    {
        lock (_gate)
        {
            if (!_ports.TryGetValue(port, out var responder))
            {
                return null;
            }

            var transport = new FakeTransport(port, responder);
            _opened.Add(transport);
            return transport;
        }
    }
}
