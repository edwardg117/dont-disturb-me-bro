using DndTray.Teams;

namespace DndTray.Tests;

public class TeamsFollowerTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    private static PresenceResult Ok(string availability) => new(PresenceOutcome.Ok, availability);
    private static readonly PresenceResult Error = new(PresenceOutcome.Error, null);
    private static readonly PresenceResult NotSignedIn = new(PresenceOutcome.NotSignedIn, null);
    private static readonly PresenceResult NotConfigured = new(PresenceOutcome.NotConfigured, null);

    /// <summary>Returns the scripted results in order; the last one repeats.</summary>
    private sealed class ScriptedSource(params PresenceResult[] script) : IPresenceSource
    {
        private int _next;

        public int Calls => Volatile.Read(ref _next);

        public Task<PresenceResult> GetAsync(CancellationToken ct)
        {
            var i = Interlocked.Increment(ref _next) - 1;
            return Task.FromResult(script[Math.Min(i, script.Length - 1)]);
        }
    }

    private sealed class ThrowingSource : IPresenceSource
    {
        public Task<PresenceResult> GetAsync(CancellationToken ct) => throw new InvalidOperationException("boom");
    }

    /// <summary>Records every setSign call; returns the scripted results in order, then true.</summary>
    private sealed class SignRecorder(params bool[] results)
    {
        private readonly List<bool> _calls = [];

        public IReadOnlyList<bool> Calls { get { lock (_calls) return [.. _calls]; } }

        public Task<bool> SetAsync(bool on)
        {
            lock (_calls)
            {
                var i = _calls.Count;
                _calls.Add(on);
                return Task.FromResult(i < results.Length ? results[i] : true);
            }
        }
    }

    private static (TeamsFollower Follower, List<string> Status) Make(IPresenceSource src, SignRecorder sign)
    {
        var f = new TeamsFollower(src, sign.SetAsync, TimeSpan.FromMilliseconds(1));
        var status = new List<string>();
        f.StatusText += s => { lock (status) status.Add(s); };
        return (f, status);
    }

    private static async Task Poll(TeamsFollower f, int times)
    {
        for (var i = 0; i < times; i++)
        {
            await f.PollOnceAsync();
        }
    }

    [Fact]
    public async Task Follows_changes_and_applies_first_value_once()
    {
        var sign = new SignRecorder();
        var (f, _) = Make(new ScriptedSource(Ok("Available"), Ok("Busy"), Ok("Busy"), Ok("Available")), sign);
        await Poll(f, 4);
        Assert.Equal([false, true, false], sign.Calls);
    }

    [Fact]
    public async Task Error_leaves_sign_alone_and_shows_unavailable()
    {
        var sign = new SignRecorder();
        var (f, status) = Make(new ScriptedSource(Ok("Busy"), Error, Ok("Busy")), sign);
        await Poll(f, 3);
        Assert.Equal([true], sign.Calls);
        Assert.Equal(["Teams: Busy", "Teams: unavailable", "Teams: Busy"], status);
    }

    [Fact]
    public async Task Not_signed_in_leaves_sign_alone()
    {
        var sign = new SignRecorder();
        var (f, status) = Make(new ScriptedSource(Ok("Busy"), NotSignedIn), sign);
        await Poll(f, 2);
        Assert.Equal([true], sign.Calls);
        Assert.Equal("Teams: not signed in", status[^1]);
    }

    [Fact]
    public async Task Not_configured_shows_not_set_up()
    {
        var sign = new SignRecorder();
        var (f, status) = Make(new ScriptedSource(NotConfigured), sign);
        await Poll(f, 1);
        Assert.Empty(sign.Calls);
        Assert.Equal(["Teams: not set up"], status);
    }

    [Fact]
    public async Task Disabled_sends_nothing_and_enabling_applies_current_value()
    {
        var sign = new SignRecorder();
        var (f, _) = Make(new ScriptedSource(Ok("Busy")), sign);
        f.Enabled = false;
        await Poll(f, 2);
        Assert.Empty(sign.Calls);

        f.Enabled = true;
        await Poll(f, 2);
        Assert.Equal([true], sign.Calls);
    }

    [Fact]
    public async Task Failed_set_is_retried_next_poll()
    {
        var sign = new SignRecorder(false, true);
        var (f, _) = Make(new ScriptedSource(Ok("Busy"), Ok("Busy"), Ok("Busy")), sign);
        await Poll(f, 3);
        Assert.Equal([true, true], sign.Calls);
    }

    [Fact]
    public async Task Throwing_set_is_retried_next_poll()
    {
        var calls = 0;
        var f = new TeamsFollower(new ScriptedSource(Ok("Busy")), _ =>
        {
            if (Interlocked.Increment(ref calls) == 1)
            {
                throw new InvalidOperationException("boom");
            }

            return Task.FromResult(true);
        }, TimeSpan.FromMilliseconds(1));
        await Poll(f, 3);
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task ForceReapply_resends_unchanged_value()
    {
        var sign = new SignRecorder();
        var (f, _) = Make(new ScriptedSource(Ok("Busy"), Ok("Busy")), sign);
        await f.PollOnceAsync();
        f.ForceReapply();
        await f.PollOnceAsync();
        Assert.Equal([true, true], sign.Calls);
    }

    [Fact]
    public async Task Throwing_source_shows_unavailable_and_does_not_throw()
    {
        var sign = new SignRecorder();
        var (f, status) = Make(new ThrowingSource(), sign);
        await f.PollOnceAsync();
        Assert.Empty(sign.Calls);
        Assert.Equal(["Teams: unavailable"], status);
    }

    [Fact]
    public async Task Throwing_status_handler_does_not_break_polling()
    {
        var sign = new SignRecorder();
        var f = new TeamsFollower(new ScriptedSource(Ok("Busy")), sign.SetAsync, TimeSpan.FromMilliseconds(1));
        f.StatusText += _ => throw new InvalidOperationException("boom");
        await f.PollOnceAsync();
        Assert.Equal([true], sign.Calls);
    }

    [Theory]
    [InlineData("Busy", "Teams: Busy")]
    [InlineData("DoNotDisturb", "Teams: Do Not Disturb")]
    [InlineData("BeRightBack", "Teams: Be Right Back")]
    [InlineData("BusyIdle", "Teams: Busy Idle")]
    [InlineData("AvailableIdle", "Teams: Available Idle")]
    [InlineData("Available", "Teams: Available")]
    [InlineData("SomethingNewFromGraph", "Teams: SomethingNewFromGraph")]
    public async Task Status_spells_out_availability(string availability, string expected)
    {
        var (f, status) = Make(new ScriptedSource(Ok(availability)), new SignRecorder());
        await f.PollOnceAsync();
        Assert.Equal([expected], status);
    }

    [Fact]
    public async Task Polls_do_not_overlap()
    {
        var src = new GatedSource();
        var f = new TeamsFollower(src, _ => Task.FromResult(true), TimeSpan.FromMilliseconds(1));

        var first = f.PollOnceAsync();
        await src.Entered.Task.WaitAsync(Wait);
        var second = f.PollOnceAsync();

        Assert.False(second.IsCompleted);
        Assert.Equal(1, src.Calls);

        src.Release.SetResult();
        await Task.WhenAll(first, second).WaitAsync(Wait);
        Assert.Equal(2, src.Calls);
        Assert.Equal(1, src.MaxConcurrent);
    }

    [Theory]
    [InlineData(PresenceOutcome.Ok, "Busy", false, "Teams: Busy")]
    [InlineData(PresenceOutcome.Ok, "Busy", true, "Teams: Busy (paused)")]
    [InlineData(PresenceOutcome.Ok, "DoNotDisturb", true, "Teams: Do Not Disturb (paused)")]
    [InlineData(PresenceOutcome.NotSignedIn, null, true, "Teams: not signed in")]
    [InlineData(PresenceOutcome.NotConfigured, null, true, "Teams: not set up")]
    [InlineData(PresenceOutcome.Error, null, true, "Teams: unavailable")]
    [InlineData(PresenceOutcome.Ok, "", true, "Teams: unavailable")]
    public void Status_shows_paused_only_after_an_availability(PresenceOutcome outcome, string? availability, bool paused, string expected)
    {
        Assert.Equal(expected, TeamsFollower.StatusFor(new PresenceResult(outcome, availability), paused));
    }

    [Fact]
    public async Task Status_is_marked_paused_while_paused_and_refresh_updates_it()
    {
        var paused = true;
        var (f, status) = Make(new ScriptedSource(Ok("Busy")), new SignRecorder());
        f.IsPaused = () => paused;

        await f.PollOnceAsync();
        paused = false;
        f.RefreshStatus(); // e.g. the gate reopened: no need to wait for the next poll

        Assert.Equal(["Teams: Busy (paused)", "Teams: Busy"], status);
    }

    [Fact]
    public void Refresh_before_any_poll_raises_nothing()
    {
        var (f, status) = Make(new ScriptedSource(Ok("Busy")), new SignRecorder());
        f.RefreshStatus();
        Assert.Empty(status);
    }

    [Fact]
    public async Task Unticking_follow_teams_during_a_poll_sends_nothing()
    {
        var src = new GatedSource();
        var sign = new SignRecorder();
        var f = new TeamsFollower(src, sign.SetAsync, TimeSpan.FromMilliseconds(1));

        var poll = f.PollOnceAsync();
        await src.Entered.Task.WaitAsync(Wait);
        f.Enabled = false; // user unticks while Graph is being read
        src.Release.SetResult();
        await poll.WaitAsync(Wait);

        Assert.Empty(sign.Calls);
    }

    [Fact]
    public async Task Unticking_during_status_update_sends_nothing()
    {
        // StatusText is raised after the read and before the sign is commanded: the last moment to untick.
        var sign = new SignRecorder();
        var f = new TeamsFollower(new ScriptedSource(Ok("Busy")), sign.SetAsync, TimeSpan.FromMilliseconds(1));
        f.StatusText += _ => f.Enabled = false;

        await f.PollOnceAsync();

        Assert.Empty(sign.Calls);
    }

    [Fact]
    public async Task RunAsync_keeps_polling_after_errors_and_stops_on_cancel()
    {
        using var cts = new CancellationTokenSource();
        var reachedBusy = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var src = new ScriptedSource(Error, NotSignedIn, Error, Ok("Busy"));
        var f = new TeamsFollower(src, on =>
        {
            reachedBusy.TrySetResult();
            return Task.FromResult(true);
        }, TimeSpan.FromMilliseconds(1));

        var run = f.RunAsync(cts.Token);
        await reachedBusy.Task.WaitAsync(Wait);
        cts.Cancel();
        await run.WaitAsync(Wait); // completes normally, no exception

        Assert.True(src.Calls >= 4);
    }

    [Fact]
    public async Task RunAsync_survives_a_throwing_source()
    {
        using var cts = new CancellationTokenSource();
        var src = new CountingThrowingSource(3);
        var f = new TeamsFollower(src, _ => Task.FromResult(true), TimeSpan.FromMilliseconds(1));

        var run = f.RunAsync(cts.Token);
        await src.Reached.Task.WaitAsync(Wait);
        cts.Cancel();
        await run.WaitAsync(Wait);
    }

    private sealed class GatedSource : IPresenceSource
    {
        private int _calls;
        private int _inside;
        private int _max;

        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Calls => Volatile.Read(ref _calls);
        public int MaxConcurrent => Volatile.Read(ref _max);

        public async Task<PresenceResult> GetAsync(CancellationToken ct)
        {
            Interlocked.Increment(ref _calls);
            var inside = Interlocked.Increment(ref _inside);
            InterlockedMax(ref _max, inside);
            Entered.TrySetResult();
            await Release.Task;
            Interlocked.Decrement(ref _inside);
            return Ok("Busy");
        }

        private static void InterlockedMax(ref int target, int value)
        {
            int seen;
            while (value > (seen = Volatile.Read(ref target)) && Interlocked.CompareExchange(ref target, value, seen) != seen)
            {
            }
        }
    }

    /// <summary>Always throws; signals once it has been called <c>n</c> times.</summary>
    private sealed class CountingThrowingSource(int n) : IPresenceSource
    {
        private int _calls;

        public TaskCompletionSource Reached { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<PresenceResult> GetAsync(CancellationToken ct)
        {
            if (Interlocked.Increment(ref _calls) >= n)
            {
                Reached.TrySetResult();
            }

            throw new InvalidOperationException("boom");
        }
    }
}
