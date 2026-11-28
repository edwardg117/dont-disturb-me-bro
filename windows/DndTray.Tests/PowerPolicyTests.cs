using System.Diagnostics;
using DndTray.Core;
using Microsoft.Win32;

namespace DndTray.Tests;

public class PowerPolicyTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    [Theory]
    [InlineData(AppEvent.Suspend, new[] { PowerAction.SignOff })]
    [InlineData(AppEvent.SessionEnding, new[] { PowerAction.SignOff })]
    [InlineData(AppEvent.Exit, new[] { PowerAction.SignOff })]
    [InlineData(AppEvent.Resume, new[] { PowerAction.OpenGate, PowerAction.ReapplyTeams, PowerAction.PollTeams })]
    [InlineData(AppEvent.HubConnected, new[] { PowerAction.ReapplyTeams, PowerAction.PollTeams })]
    public void Actions_for_each_event_in_order(AppEvent e, PowerAction[] expected)
    {
        Assert.Equal(expected, PowerPolicy.ActionsFor(e));
    }

    [Fact]
    public void Unlock_reopens_only_if_closed_then_reapplies_and_polls()
    {
        Assert.Equal([PowerAction.OpenGateOrStop, PowerAction.ReapplyTeams, PowerAction.PollTeams], PowerPolicy.ActionsFor(AppEvent.Unlock));
    }

    [Fact]
    public void Ticking_follow_teams_only_opens_the_gate()
    {
        Assert.Equal([PowerAction.OpenGate], PowerPolicy.ActionsFor(AppEvent.FollowTeamsTicked));
    }

    [Theory]
    [InlineData(SessionSwitchReason.SessionUnlock, AppEvent.Unlock)]
    [InlineData(SessionSwitchReason.ConsoleConnect, AppEvent.Unlock)]
    public void Session_switches_that_mean_the_user_is_back(SessionSwitchReason reason, AppEvent expected)
    {
        Assert.Equal(expected, PowerPolicy.FromSessionSwitch(reason));
    }

    [Theory]
    [InlineData(SessionSwitchReason.SessionLock)] // locking the PC does nothing
    [InlineData(SessionSwitchReason.ConsoleDisconnect)]
    [InlineData(SessionSwitchReason.RemoteConnect)]
    [InlineData(SessionSwitchReason.RemoteDisconnect)]
    [InlineData(SessionSwitchReason.SessionLogon)]
    [InlineData(SessionSwitchReason.SessionLogoff)]
    [InlineData(SessionSwitchReason.SessionRemoteControl)]
    public void Other_session_switches_do_nothing(SessionSwitchReason reason)
    {
        Assert.Null(PowerPolicy.FromSessionSwitch(reason));
    }

    [Fact]
    public async Task Unlock_with_gate_closed_opens_reapplies_and_polls()
    {
        var rec = new Recorder();
        var polled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = new PowerHandler(
            () => Task.FromResult(true),
            () => { rec.Add("open"); return true; }, // it was closed
            () => rec.Add("reapply"),
            () => { rec.Add("poll"); polled.TrySetResult(); return Task.CompletedTask; },
            TimeSpan.FromSeconds(1));

        handler.Handle(AppEvent.Unlock);

        await polled.Task.WaitAsync(Wait);
        Assert.Equal(["open", "reapply", "poll"], rec.Calls);
    }

    [Fact]
    public async Task Unlock_with_gate_open_does_nothing_more()
    {
        var rec = new Recorder();
        var handler = new PowerHandler(
            () => { rec.Add("off"); return Task.FromResult(true); },
            () => { rec.Add("open"); return false; }, // already open
            () => rec.Add("reapply"),
            () => { rec.Add("poll"); return Task.CompletedTask; },
            TimeSpan.FromSeconds(1));

        handler.Handle(AppEvent.Unlock);
        await Task.Delay(50); // a poll would be on the thread pool; give it a chance to show up

        Assert.Equal(["open"], rec.Calls);
    }

    [Theory]
    [InlineData(PowerModes.Suspend, AppEvent.Suspend)]
    [InlineData(PowerModes.Resume, AppEvent.Resume)]
    public void Power_modes_map_to_events(PowerModes mode, AppEvent expected)
    {
        Assert.Equal(expected, PowerPolicy.FromPowerMode(mode));
    }

    [Fact]
    public void Battery_status_change_does_nothing()
    {
        Assert.Null(PowerPolicy.FromPowerMode(PowerModes.StatusChange));
    }

    private sealed class Recorder
    {
        private readonly List<string> _calls = [];
        public IReadOnlyList<string> Calls { get { lock (_calls) return [.. _calls]; } }
        public void Add(string s) { lock (_calls) _calls.Add(s); }
    }

    [Fact]
    public void Suspend_sends_sign_off_and_waits_for_it()
    {
        var rec = new Recorder();
        var handler = new PowerHandler(
            async () => { await Task.Delay(50); rec.Add("off"); return true; },
            () => true,
            () => rec.Add("reapply"),
            () => { rec.Add("poll"); return Task.CompletedTask; },
            TimeSpan.FromSeconds(1));

        handler.Handle(AppEvent.Suspend);

        Assert.Equal(["off"], rec.Calls); // finished before Handle returned
    }

    [Fact]
    public void Sign_off_wait_is_capped_when_the_hub_hangs()
    {
        var handler = new PowerHandler(
            () => new TaskCompletionSource<bool>().Task, // never completes
            () => true,
            () => { },
            () => Task.CompletedTask,
            TimeSpan.FromMilliseconds(200));

        var sw = Stopwatch.StartNew();
        handler.Handle(AppEvent.SessionEnding);

        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(2), $"took {sw.Elapsed}");
    }

    [Fact]
    public void Sign_off_runs_without_the_callers_synchronization_context()
    {
        // A UI-style context that never runs posted work: anything that tried to resume on it would hang.
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new BlackHoleContext());
        try
        {
            SynchronizationContext? seen = new BlackHoleContext();
            var done = false;
            var handler = new PowerHandler(
                async () =>
                {
                    seen = SynchronizationContext.Current;
                    await Task.Delay(20);
                    done = true;
                    return true;
                },
                () => true,
                () => { },
                () => Task.CompletedTask,
                TimeSpan.FromSeconds(1));

            handler.Handle(AppEvent.Exit);

            Assert.Null(seen);
            Assert.True(done);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    [Fact]
    public void Throwing_sign_off_does_not_escape()
    {
        var handler = new PowerHandler(
            () => throw new InvalidOperationException("boom"),
            () => true,
            () => { },
            () => Task.CompletedTask,
            TimeSpan.FromSeconds(1));

        handler.Handle(AppEvent.Suspend);
        handler.Handle(AppEvent.Exit);
    }

    [Fact]
    public void Faulted_sign_off_task_does_not_escape()
    {
        var handler = new PowerHandler(
            () => Task.FromException<bool>(new IOException("port gone")),
            () => true,
            () => { },
            () => Task.CompletedTask,
            TimeSpan.FromSeconds(1));

        handler.Handle(AppEvent.SessionEnding);
    }

    [Fact]
    public async Task Resume_opens_then_reapplies_then_polls_and_does_not_wait_for_the_poll()
    {
        var rec = new Recorder();
        var pollStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releasePoll = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = new PowerHandler(
            () => { rec.Add("off"); return Task.FromResult(true); },
            () => { rec.Add("open"); return true; },
            () => rec.Add("reapply"),
            async () => { rec.Add("poll"); pollStarted.TrySetResult(); await releasePoll.Task; },
            TimeSpan.FromSeconds(1));

        handler.Handle(AppEvent.Resume); // returns although the poll is still blocked

        await pollStarted.Task.WaitAsync(Wait);
        Assert.Equal(["open", "reapply", "poll"], rec.Calls);
        releasePoll.SetResult();
    }

    [Fact]
    public async Task Hub_connected_reapplies_and_polls_now()
    {
        var rec = new Recorder();
        var polled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = new PowerHandler(
            () => Task.FromResult(true),
            () => true,
            () => rec.Add("reapply"),
            () => { rec.Add("poll"); polled.TrySetResult(); return Task.CompletedTask; },
            TimeSpan.FromSeconds(1));

        handler.Handle(AppEvent.HubConnected);

        await polled.Task.WaitAsync(Wait);
        Assert.Equal(["reapply", "poll"], rec.Calls);
    }

    [Fact]
    public void Throwing_reapply_and_poll_do_not_escape()
    {
        var handler = new PowerHandler(
            () => Task.FromResult(true),
            () => true,
            () => throw new InvalidOperationException("boom"),
            () => throw new InvalidOperationException("boom"),
            TimeSpan.FromSeconds(1));

        handler.Handle(AppEvent.Resume);
    }

    private sealed class BlackHoleContext : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state) { }
        public override void Send(SendOrPostCallback d, object? state) { }
    }
}
