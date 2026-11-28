using System.Diagnostics;
using DndTray.Core;
using DndTray.Teams;

namespace DndTray.Tests;

public class SignGateTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    /// <summary>Records every command that reached the hub, in order.</summary>
    private sealed class Hub
    {
        private readonly List<bool> _sent = [];
        public IReadOnlyList<bool> Sent { get { lock (_sent) return [.. _sent]; } }

        public Task<bool> SetAsync(bool on)
        {
            lock (_sent) _sent.Add(on);
            return Task.FromResult(true);
        }
    }

    /// <summary>Busy, but each read waits until released, like a Graph call in flight.</summary>
    private sealed class GatedSource : IPresenceSource
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<PresenceResult> GetAsync(CancellationToken ct)
        {
            Entered.TrySetResult();
            await Release.Task;
            return new PresenceResult(PresenceOutcome.Ok, "Busy");
        }
    }

    private sealed class BusySource : IPresenceSource
    {
        public Task<PresenceResult> GetAsync(CancellationToken ct) =>
            Task.FromResult(new PresenceResult(PresenceOutcome.Ok, "Busy"));
    }

    private static PowerHandler HandlerFor(SignGate gate, TeamsFollower follower, TimeSpan wait) =>
        new(gate.CloseAndSignOffAsync, gate.Open, follower.ForceReapply, follower.PollOnceAsync, wait);

    [Fact]
    public async Task Poll_in_flight_during_suspend_sends_nothing_after_the_off()
    {
        var hub = new Hub();
        var gate = new SignGate(hub.SetAsync);
        var src = new GatedSource();
        var follower = new TeamsFollower(src, gate.SendAsync, TimeSpan.FromMilliseconds(1));

        var poll = follower.PollOnceAsync();
        await src.Entered.Task.WaitAsync(Wait);
        HandlerFor(gate, follower, TimeSpan.FromSeconds(1)).Handle(AppEvent.Suspend);
        src.Release.SetResult(); // Graph answers "Busy" after the PC started going to sleep
        await poll.WaitAsync(Wait);

        Assert.Equal([false], hub.Sent);
    }

    [Fact]
    public async Task Send_already_past_the_gate_finishes_before_the_off()
    {
        var sent = new List<bool>();
        var firstEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new SignGate(async on =>
        {
            lock (sent) sent.Add(on);
            if (on)
            {
                firstEntered.TrySetResult();
                await releaseFirst.Task; // a slow hub write of SET 1
            }

            return true;
        });

        var send = gate.SendAsync(true);
        await firstEntered.Task.WaitAsync(Wait);
        var off = gate.CloseAndSignOffAsync();
        Assert.False(off.IsCompleted); // waits for the write in progress
        lock (sent) Assert.Equal([true], sent);

        releaseFirst.SetResult();
        Assert.True(await send.WaitAsync(Wait));
        Assert.True(await off.WaitAsync(Wait));
        Assert.Equal([true, false], sent); // the last command is off
        Assert.False(await gate.SendAsync(true));
        Assert.Equal([true, false], sent);
    }

    [Fact]
    public async Task After_open_and_reapply_the_next_poll_sends_the_current_value()
    {
        var hub = new Hub();
        var gate = new SignGate(hub.SetAsync);
        var follower = new TeamsFollower(new BusySource(), gate.SendAsync, TimeSpan.FromMilliseconds(1));
        await follower.PollOnceAsync(); // on
        await gate.CloseAndSignOffAsync(); // suspend: off

        gate.Open();
        follower.ForceReapply();
        await follower.PollOnceAsync();

        Assert.Equal([true, false, true], hub.Sent);
    }

    [Fact]
    public async Task Resume_opens_the_gate_and_reapplies()
    {
        var hub = new Hub();
        var gate = new SignGate(hub.SetAsync);
        var polled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var follower = new TeamsFollower(new BusySource(), async on =>
        {
            var r = await gate.SendAsync(on);
            polled.TrySetResult();
            return r;
        }, TimeSpan.FromMilliseconds(1));
        await follower.PollOnceAsync();
        polled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = HandlerFor(gate, follower, TimeSpan.FromSeconds(1));
        handler.Handle(AppEvent.Suspend);

        handler.Handle(AppEvent.Resume);
        await polled.Task.WaitAsync(Wait);

        Assert.Equal([true, false, true], hub.Sent);
    }

    [Fact]
    public async Task While_closed_follower_sends_nothing_and_retries_after_reopen()
    {
        var hub = new Hub();
        var gate = new SignGate(hub.SetAsync);
        await gate.CloseAndSignOffAsync();
        var follower = new TeamsFollower(new BusySource(), gate.SendAsync, TimeSpan.FromMilliseconds(1));

        await follower.PollOnceAsync();
        await follower.PollOnceAsync();
        Assert.Equal([false], hub.Sent); // only the sign-off

        gate.Open();
        await follower.PollOnceAsync(); // no ForceReapply: the refused send re-armed the follower

        Assert.Equal([false, true], hub.Sent);
    }

    [Fact]
    public void Hub_connected_does_not_open_the_gate()
    {
        var hub = new Hub();
        var gate = new SignGate(hub.SetAsync);
        var follower = new TeamsFollower(new BusySource(), gate.SendAsync, TimeSpan.FromMilliseconds(1));
        var handler = HandlerFor(gate, follower, TimeSpan.FromSeconds(1));

        handler.Handle(AppEvent.Suspend);
        handler.Handle(AppEvent.HubConnected);

        Assert.False(gate.IsOpen);
    }

    [Fact]
    public async Task Bound_holds_and_gate_closes_when_the_hub_hangs()
    {
        var calls = 0;
        var gate = new SignGate(_ =>
        {
            Interlocked.Increment(ref calls);
            return new TaskCompletionSource<bool>().Task; // never completes, holding the lock
        });
        _ = gate.SendAsync(true); // an in-flight follower send that hangs
        var follower = new TeamsFollower(new BusySource(), gate.SendAsync, TimeSpan.FromMilliseconds(1));

        var sw = Stopwatch.StartNew();
        HandlerFor(gate, follower, TimeSpan.FromMilliseconds(200)).Handle(AppEvent.SessionEnding);

        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(2), $"took {sw.Elapsed}");
        Assert.False(gate.IsOpen);
        Assert.False(await gate.SendAsync(true).WaitAsync(Wait)); // refused at once, not queued behind the hang
        Assert.Equal(1, Volatile.Read(ref calls));
    }

    [Fact]
    public async Task Open_reports_whether_it_was_closed_and_raises_changes()
    {
        var gate = new SignGate(new Hub().SetAsync);
        var changes = new List<bool>();
        gate.OpenChanged += open => changes.Add(open);

        Assert.False(gate.Open()); // already open: no-op, no event
        await gate.CloseAndSignOffAsync();
        await gate.CloseAndSignOffAsync(); // already closed: no second event
        Assert.True(gate.Open());
        Assert.False(gate.Open());

        Assert.Equal([false, true], changes);
    }

    [Fact]
    public async Task Throwing_change_handler_does_not_break_the_gate()
    {
        var hub = new Hub();
        var gate = new SignGate(hub.SetAsync);
        gate.OpenChanged += _ => throw new InvalidOperationException("boom");

        Assert.True(await gate.CloseAndSignOffAsync());
        Assert.True(gate.Open());
        Assert.Equal([false], hub.Sent);
    }

    [Fact]
    public async Task Lock_and_unlock_with_gate_open_keep_a_manual_override()
    {
        var hub = new Hub();
        var gate = new SignGate(hub.SetAsync);
        var follower = new TeamsFollower(new BusySource(), gate.SendAsync, TimeSpan.FromMilliseconds(1));
        await follower.PollOnceAsync(); // Teams: on
        await hub.SetAsync(false); // the user toggles the sign off by hand (not gated)

        HandlerFor(gate, follower, TimeSpan.FromSeconds(1)).Handle(AppEvent.Unlock);
        await follower.PollOnceAsync(); // a later regular poll: Teams unchanged

        Assert.Equal([true, false], hub.Sent); // the manual off survived
    }

    [Fact]
    public async Task Unlock_after_a_cancelled_logoff_resumes_following()
    {
        var hub = new Hub();
        var gate = new SignGate(hub.SetAsync);
        var polled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var follower = new TeamsFollower(new BusySource(), async on =>
        {
            var r = await gate.SendAsync(on);
            if (r) polled.TrySetResult();
            return r;
        }, TimeSpan.FromMilliseconds(1));
        var handler = HandlerFor(gate, follower, TimeSpan.FromSeconds(1));
        handler.Handle(AppEvent.SessionEnding); // then the user cancels the logoff

        handler.Handle(AppEvent.Unlock);
        await polled.Task.WaitAsync(Wait);

        Assert.True(gate.IsOpen);
        Assert.Equal([false, true], hub.Sent);
    }

    [Fact]
    public async Task Ticking_follow_teams_reopens_a_closed_gate_and_the_next_poll_applies()
    {
        var hub = new Hub();
        var gate = new SignGate(hub.SetAsync);
        var follower = new TeamsFollower(new BusySource(), gate.SendAsync, TimeSpan.FromMilliseconds(1));
        var handler = HandlerFor(gate, follower, TimeSpan.FromSeconds(1));
        await follower.PollOnceAsync(); // on
        follower.Enabled = false; // user unticks
        handler.Handle(AppEvent.SessionEnding); // gate closed, sign off

        // What Program does on tick: open the gate, then enable the follower.
        handler.Handle(AppEvent.FollowTeamsTicked);
        follower.Enabled = true;
        await follower.PollOnceAsync();

        Assert.True(gate.IsOpen);
        Assert.Equal([true, false, true], hub.Sent);
    }

    [Fact]
    public async Task Throwing_inner_setter_returns_false()
    {
        var gate = new SignGate(_ => throw new InvalidOperationException("boom"));
        Assert.False(await gate.SendAsync(true));
        Assert.False(await gate.CloseAndSignOffAsync());
    }
}
