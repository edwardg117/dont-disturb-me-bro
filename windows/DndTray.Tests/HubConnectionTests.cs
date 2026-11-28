using System.Threading.Channels;
using DndTray.Core;
using DndTray.Device;

namespace DndTray.Tests;

public sealed class HubConnectionTests : IAsyncDisposable
{
    private static readonly TimeSpan Safety = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan ShortHandshake = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan ShortRetry = TimeSpan.FromMilliseconds(10);

    private readonly FakeTransportFactory _factory = new();
    private readonly Channel<(bool Connected, HubState? LastState)> _connected = Channel.CreateUnbounded<(bool, HubState?)>();
    private readonly Channel<HubState> _states = Channel.CreateUnbounded<HubState>();
    private readonly CancellationTokenSource _cts = new();
    private readonly HubConnection _hub;
    private Task? _run;

    public HubConnectionTests()
    {
        _hub = new HubConnection(_factory, ShortRetry, ShortHandshake) { WriteTimeout = ShortHandshake };
        _hub.ConnectedChanged += c => _connected.Writer.TryWrite((c, _hub.LastState));
        _hub.StateReceived += s => _states.Writer.TryWrite(s);
    }

    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        if (_run is not null)
        {
            await _run.WaitAsync(Safety);
        }

        _cts.Dispose();
    }

    private void Start() => _run = _hub.RunAsync(_cts.Token);

    private async Task<bool> NextConnected() => (await _connected.Reader.ReadAsync().AsTask().WaitAsync(Safety)).Connected;

    private async Task<HubState> NextState() => await _states.Reader.ReadAsync().AsTask().WaitAsync(Safety);

    [Fact]
    public async Task Connects_to_port_that_answers_hello()
    {
        _factory.Plug("COM3", FakeTransport.Silent);
        _factory.Plug("COM7", FakeTransport.Hub());

        Start();

        Assert.True(await NextConnected());
        Assert.True(_hub.IsConnected);
        var com3 = Assert.Single(_factory.Opened("COM3"));
        Assert.Equal(["HELLO"], com3.Written);
        Assert.True(com3.Disposed);
        Assert.Equal("HELLO", Assert.Single(_factory.Opened("COM7")).Written.First());
    }

    [Fact]
    public async Task Hub_that_sends_state_before_hello_reply_is_accepted()
    {
        _factory.Plug("COM7", line => line == "HELLO"
            ? ["STATE on=1 link=1 src=button", "junk", "DND-HUB 1"]
            : FakeTransport.Hub()(line));

        Start();

        Assert.True(await NextConnected());
        Assert.Equal(["HELLO", "GET"], Assert.Single(_factory.Opened("COM7")).Written);
    }

    [Fact]
    public async Task Throwing_handlers_do_not_stop_reconnection()
    {
        _hub.ConnectedChanged += c =>
        {
            if (!c)
            {
                throw new InvalidOperationException("handler fault on disconnect");
            }
        };
        _hub.StateReceived += _ => throw new InvalidOperationException("handler fault on state");
        _factory.Plug("COM3", FakeTransport.Hub());

        Start();

        Assert.True(await NextConnected());
        Assert.Equal(new HubState(false, true, "pc"), await NextState());
        Assert.True(_hub.IsConnected); // the StateReceived fault did not drop the connection

        _factory.Unplug("COM3");
        _factory.Plug("COM9", FakeTransport.Hub("button"));

        Assert.False(await NextConnected());
        Assert.True(await NextConnected());
        Assert.Equal(new HubState(false, true, "button"), await NextState());
        Assert.False(_run!.IsCompleted);
    }

    [Fact]
    public async Task Hung_set_write_times_out_and_does_not_block_disconnect()
    {
        _factory.Plug("COM7", FakeTransport.Hub());

        Start();

        Assert.True(await NextConnected());
        var hub = Assert.Single(_factory.Opened("COM7"));
        hub.HangOnWrite = "SET 1";

        Assert.False(await _hub.SetAsync(true).WaitAsync(Safety));

        _factory.Unplug("COM7");
        Assert.False(await NextConnected());
        Assert.True(hub.Disposed);
    }

    /// <summary>A port answering anything but <c>DND-HUB 1</c> is skipped once the handshake times out.</summary>
    [Fact]
    public async Task Wrong_reply_is_not_the_hub()
    {
        _factory.Plug("COM3", FakeTransport.AlwaysReplies("OK"));
        _factory.Plug("COM7", FakeTransport.Hub());

        Start();

        Assert.True(await NextConnected());
        var com3 = Assert.Single(_factory.Opened("COM3"));
        Assert.Equal(["HELLO"], com3.Written);
        Assert.True(com3.Disposed);
        Assert.Single(_factory.Opened("COM7"));
    }

    [Fact]
    public async Task State_lines_raise_events_and_logs_are_ignored()
    {
        _factory.Plug("COM7", FakeTransport.Hub());

        Start();

        Assert.True(await NextConnected());
        Assert.Equal(new HubState(false, true, "pc"), await NextState());

        var hub = Assert.Single(_factory.Opened("COM7"));
        Assert.Equal(["HELLO", "GET"], hub.Written);
        hub.Push("# STATE on=1 link=1 src=phone");
        hub.Push("garbage");
        hub.Push("STATE on=1 link=0 src=button\r");

        Assert.Equal(new HubState(true, false, "button"), await NextState());
        Assert.Equal(new HubState(true, false, "button"), _hub.LastState);
        Assert.False(_states.Reader.TryRead(out _));
    }

    [Fact]
    public async Task Unplug_then_replug_on_new_port_reconnects()
    {
        _factory.Plug("COM3", FakeTransport.Hub());

        Start();

        Assert.True(await NextConnected());
        await NextState();
        Assert.NotNull(_hub.LastState);

        _factory.Unplug("COM3");
        _factory.Plug("COM9", FakeTransport.Hub("button"));

        var (connected, stateWhenLost) = await _connected.Reader.ReadAsync().AsTask().WaitAsync(Safety);
        Assert.False(connected);
        Assert.Null(stateWhenLost);
        Assert.True(Assert.Single(_factory.Opened("COM3")).Disposed);

        Assert.True(await NextConnected());
        Assert.Equal(new HubState(false, true, "button"), await NextState());
        Assert.True(_hub.IsConnected);
        Assert.Single(_factory.Opened("COM9"));
    }

    [Fact]
    public async Task Set_when_disconnected_returns_false()
    {
        Assert.False(_hub.IsConnected);
        Assert.False(await _hub.SetAsync(true));

        _factory.Plug("COM3", FakeTransport.Hub());
        Start();
        Assert.True(await NextConnected());
        _factory.Unplug("COM3");
        Assert.False(await NextConnected());

        Assert.False(await _hub.SetAsync(true));
    }

    [Fact]
    public async Task Set_writes_command()
    {
        _factory.Plug("COM7", FakeTransport.Hub());

        Start();

        Assert.True(await NextConnected());
        await NextState();

        Assert.True(await _hub.SetAsync(true));

        Assert.Contains("SET 1", Assert.Single(_factory.Opened("COM7")).Written);
        Assert.Equal(new HubState(true, true, "pc"), await NextState());
    }
}
