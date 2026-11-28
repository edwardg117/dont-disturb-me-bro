using DndTray.Device;

namespace DndTray.Tests;

public class SerialHubTransportFactoryTests
{
    private static readonly TimeSpan ShortOpen = TimeSpan.FromMilliseconds(20);
    private static readonly TimeSpan Safety = TimeSpan.FromSeconds(5);

    [Fact]
    public void Failed_open_returns_null()
    {
        var factory = new SerialHubTransportFactory(_ => throw new UnauthorizedAccessException("busy"), ShortOpen);

        Assert.Null(factory.TryOpen("COM3"));
    }

    [Fact]
    public void Hanging_open_is_not_restarted_until_it_finishes()
    {
        using var gate = new ManualResetEventSlim();
        var calls = 0;
        var transports = new List<FakeTransport>();
        var factory = new SerialHubTransportFactory(port =>
        {
            Interlocked.Increment(ref calls);
            gate.Wait(Safety);
            var t = new FakeTransport(port, FakeTransport.Silent);
            lock (transports)
            {
                transports.Add(t);
            }

            return t;
        }, ShortOpen);

        Assert.Null(factory.TryOpen("COM3"));
        Assert.Null(factory.TryOpen("COM3"));
        Assert.Equal(1, calls);

        gate.Set();
        Assert.True(SpinWait.SpinUntil(() => { lock (transports) { return transports.Count == 1 && transports[0].Disposed; } }, Safety));

        Assert.NotNull(factory.TryOpen("COM3"));
        Assert.Equal(2, calls);
    }

    [Fact]
    public void Hanging_open_on_one_port_does_not_block_another()
    {
        var gate = new ManualResetEventSlim(); // not disposed: the hanging open may still be waking up when the test ends
        var factory = new SerialHubTransportFactory(port =>
        {
            if (port == "COM3")
            {
                gate.Wait(Safety);
            }

            return new FakeTransport(port, FakeTransport.Silent);
        }, ShortOpen);

        Assert.Null(factory.TryOpen("COM3"));
        Assert.NotNull(factory.TryOpen("COM7"));
        gate.Set();
    }

    [Fact]
    public void Late_open_failure_is_observed_and_frees_the_port()
    {
        const string marker = "late open failure marker";
        var unobserved = false;
        EventHandler<UnobservedTaskExceptionEventArgs> handler = (_, e) =>
        {
            if (e.Exception.Flatten().InnerExceptions.Any(x => x.Message == marker))
            {
                unobserved = true;
            }
        };

        using var gate = new ManualResetEventSlim();
        var failed = new ManualResetEventSlim();
        var calls = 0;
        var factory = new SerialHubTransportFactory(port =>
        {
            if (Interlocked.Increment(ref calls) == 1)
            {
                gate.Wait(Safety);
                failed.Set();
                throw new IOException(marker);
            }

            return new FakeTransport(port, FakeTransport.Silent);
        }, ShortOpen);

        TaskScheduler.UnobservedTaskException += handler;
        try
        {
            Assert.Null(factory.TryOpen("COM3"));
            gate.Set();
            Assert.True(failed.Wait(Safety));
            Assert.True(SpinWait.SpinUntil(() => factory.TryOpen("COM3") is not null, Safety));

            GC.Collect();
            GC.WaitForPendingFinalizers();
            Assert.False(unobserved);
        }
        finally
        {
            TaskScheduler.UnobservedTaskException -= handler;
            failed.Dispose();
        }
    }
}
