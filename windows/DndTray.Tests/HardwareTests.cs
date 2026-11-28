using System.Threading.Channels;
using DndTray.Core;
using DndTray.Device;
using Xunit.Abstractions;

namespace DndTray.Tests;

/// <summary>
/// Talks to the real hub through the real serial transport. Opt-in: does nothing unless <c>DND_HW=1</c>.
/// Ports named in <c>DND_HW_SKIP</c> (comma-separated, default <c>COM4</c>, the sign board) are never opened.
/// Leaves the sign off.
/// </summary>
public sealed class HardwareTests
{
    private static readonly TimeSpan ConnectWait = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan StateWait = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan StopWait = TimeSpan.FromSeconds(5);

    private readonly ITestOutputHelper _out;

    public HardwareTests(ITestOutputHelper output) => _out = output;

    private static bool Enabled => Environment.GetEnvironmentVariable("DND_HW") == "1";

    [Fact]
    public async Task Real_hub_connects_sets_and_survives_reconnect_without_reboot()
    {
        if (!Enabled)
        {
            return; // no hardware: the normal suite stays fast and green
        }

        var skip = (Environment.GetEnvironmentVariable("DND_HW_SKIP") ?? "COM4")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var factory = new SkippingFactory(new SerialHubTransportFactory(), skip, _out);

        await using (var a = await Session.StartAsync(factory, _out, "A"))
        {
            try
            {
                var initial = await a.NextStateAsync(_ => true);
                _out.WriteLine($"A initial: {initial}");

                Assert.True(await a.Hub.SetAsync(true));
                var on = await a.NextStateAsync(s => s.On);
                Assert.Equal("pc", on.Source);

                Assert.True(await a.Hub.SetAsync(false));
                await a.NextStateAsync(s => !s.On);

                // Leave it on, then reconnect: a reboot would report on=0 src=boot.
                Assert.True(await a.Hub.SetAsync(true));
                await a.NextStateAsync(s => s.On);
            }
            catch
            {
                // Failed before session B could switch it off: do it here, best effort, and keep the original failure.
                await a.Hub.SetAsync(false);
                throw;
            }
        }

        await using (var b = await Session.StartAsync(factory, _out, "B"))
        {
            try
            {
                var first = await b.NextStateAsync(_ => true);
                _out.WriteLine($"B first: {first}");
                Assert.True(first.On, "hub lost its state on reconnect: it rebooted");
                Assert.NotEqual("boot", first.Source);
            }
            finally
            {
                Assert.True(await b.Hub.SetAsync(false));
                await b.NextStateAsync(s => !s.On);
            }
        }
    }

    /// <summary>One <see cref="HubConnection"/> run; disposing cancels it and checks it stops and disconnects promptly.</summary>
    private sealed class Session : IAsyncDisposable
    {
        private readonly CancellationTokenSource _cts = new();
        private readonly Channel<HubState> _states = Channel.CreateUnbounded<HubState>();
        private readonly TaskCompletionSource _connected = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _disconnected = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly ITestOutputHelper _out;
        private readonly string _name;
        private Task _run = Task.CompletedTask;

        private Session(IHubTransportFactory factory, ITestOutputHelper output, string name)
        {
            _out = output;
            _name = name;
            Hub = new HubConnection(factory, TimeSpan.FromMilliseconds(500));
        }

        public HubConnection Hub { get; }

        public static async Task<Session> StartAsync(IHubTransportFactory factory, ITestOutputHelper output, string name)
        {
            var s = new Session(factory, output, name);
            s.Hub.ConnectedChanged += c =>
            {
                s.Log($"connected={c}");
                (c ? s._connected : s._disconnected).TrySetResult();
            };
            s.Hub.StateReceived += st =>
            {
                s.Log($"state {st}");
                s._states.Writer.TryWrite(st);
            };
            s._run = s.Hub.RunAsync(s._cts.Token);
            await s._connected.Task.WaitAsync(ConnectWait);
            return s;
        }

        public async Task<HubState> NextStateAsync(Func<HubState, bool> match)
        {
            using var timeout = new CancellationTokenSource(StateWait);
            while (true)
            {
                var state = await _states.Reader.ReadAsync(timeout.Token);
                if (match(state))
                {
                    return state;
                }
            }
        }

        public async ValueTask DisposeAsync()
        {
            var started = DateTime.UtcNow;
            _cts.Cancel();
            await _run.WaitAsync(StopWait); // a read that ignores cancel would hang here
            await _disconnected.Task.WaitAsync(StopWait);
            Log($"stopped in {(DateTime.UtcNow - started).TotalMilliseconds:F0} ms");
            _cts.Dispose();
        }

        private void Log(string line)
        {
            try
            {
                _out.WriteLine($"{DateTime.Now:HH:mm:ss.fff} {_name}: {line}");
            }
            catch (InvalidOperationException)
            {
                // Output helper is gone once the test has finished.
            }
        }
    }

    private sealed class SkippingFactory(IHubTransportFactory inner, string[] skip, ITestOutputHelper output) : IHubTransportFactory
    {
        public IReadOnlyList<string> ListPorts()
        {
            var all = inner.ListPorts();
            var kept = all.Where(p => !skip.Contains(p, StringComparer.OrdinalIgnoreCase)).ToList();
            output.WriteLine($"ports: [{string.Join(", ", all)}], trying [{string.Join(", ", kept)}]");
            return kept;
        }

        public IHubTransport? TryOpen(string port)
        {
            if (skip.Contains(port, StringComparer.OrdinalIgnoreCase))
            {
                return null;
            }

            var t = inner.TryOpen(port);
            output.WriteLine($"open {port}: {(t is null ? "failed" : "ok")}");
            return t;
        }
    }
}
