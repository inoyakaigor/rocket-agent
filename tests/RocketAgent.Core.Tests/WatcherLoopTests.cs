using RocketAgent.Core.Tests.Fakes;
using RocketAgent.Watcher;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §9, §10 — the host process around the tick: a pass every <c>poll_seconds</c>, the queue
/// carried out beside it, and a loop that survives one bad pass.
///
/// Nothing here sleeps and nothing here starts a process: the pause is
/// <see cref="PacingDelay"/>, the tick is <see cref="StubWatcherTick"/> and the agents are
/// <see cref="StubAgentQueue"/>. The loop is ended by cancelling after a fixed number of pauses,
/// which is also what makes the count of passes an assertion.
/// </summary>
public sealed class WatcherLoopTests
{
    private const int Passes = 3;

    /// <summary>
    /// A watchdog, not a pace: it only fires on an implementation that never comes back — an
    /// awaited agent drain, for instance — and turns that hang into a failing assertion instead
    /// of a test run that never ends.
    /// </summary>
    private static readonly TimeSpan Watchdog = TimeSpan.FromSeconds(5);

    /// <summary>The cadence of SPEC §9 is <c>poll_seconds</c>, and it is asked of the delay.</summary>
    [Fact]
    public async Task PauseBetweenTicksIsPollSeconds()
    {
        var world = new LoopWorld(new WatcherSettings { PollSeconds = 45 });

        await world.RunAsync();

        Assert.All(world.Delay.Pauses, pause => Assert.Equal(TimeSpan.FromSeconds(45), pause));
    }

    /// <summary>One pass per pause — the loop neither skips a tick nor doubles one.</summary>
    [Fact]
    public async Task LoopTicksOncePerPause()
    {
        var world = new LoopWorld();

        await world.RunAsync();

        Assert.Equal(world.Delay.Pauses.Count, world.Tick.Started);
    }

    /// <summary>
    /// Step 7 of SPEC §9 only queues; the runs of §10 are carried out by the host, and if the
    /// host never asks for them the queue fills up and nothing is ever classified.
    /// </summary>
    [Fact]
    public async Task LoopCarriesOutTheRunsTheTickQueued()
    {
        var world = new LoopWorld();

        await world.RunAsync();

        Assert.NotEqual(0, world.Agents.PendingCalls);
    }

    /// <summary>
    /// docs/bugs/38 — recovery runs once, before the first tick, and from inside the loop.
    /// Awaited in the composition root it sat outside every guard here.
    /// </summary>
    [Fact]
    public async Task AbandonedRunsAreRecoveredOnceBeforeTicking()
    {
        var world = new LoopWorld();

        await world.RunAsync();

        Assert.Equal(1, world.Agents.RecoveryCalls);
    }

    /// <summary>
    /// And a recovery that throws is a line in the log, not the end of the watcher. Measured
    /// 23 October: one row of <c>agent_runs</c> written by a newer build — status
    /// <c>closed</c> — ended the process after the «started» line for nine days running, and
    /// nothing collected, nothing was noticed and no toast was shown in all that time.
    /// </summary>
    [Fact]
    public async Task ARecoveryThatThrowsDoesNotStopTheWatcher()
    {
        var world = new LoopWorld();
        world.Agents.RecoveryFailure =
            new InvalidOperationException("unknown status 'closed' in agent_runs");

        await world.RunAsync();

        Assert.NotEqual(0, world.Tick.Started);
    }

    /// <summary>
    /// With the reason said out loud. A watcher that swallowed this would be back to the defect
    /// it was measured in: running, doing nothing, and indistinguishable from a quiet day.
    /// </summary>
    [Fact]
    public async Task TheReasonRecoveryFailedIsLogged()
    {
        var world = new LoopWorld();
        world.Agents.RecoveryFailure =
            new InvalidOperationException("unknown status 'closed' in agent_runs");

        await world.RunAsync();

        Assert.Contains(
            world.Log.Lines,
            line => line.Level == LogLevel.Error
                && line.Message.Contains("unknown status 'closed'", StringComparison.Ordinal));
    }

    /// <summary>
    /// And the second reason a run exists (SPEC §10): the digest period is checked per room
    /// inside the pipeline, so the host has to give it the chance every pass.
    /// </summary>
    [Fact]
    public async Task LoopAsksForTheDigestRunsToo()
    {
        var world = new LoopWorld();

        await world.RunAsync();

        Assert.NotEqual(0, world.Agents.DigestCalls);
    }

    /// <summary>
    /// SPEC §2: the toast is sent outside the read tick, so somebody beside the loop has to show
    /// what the tick posted. If the host never asks, the queue fills up and no toast is ever
    /// shown — the same failure as a queue of runs nobody carries out.
    /// </summary>
    [Fact]
    public async Task LoopShowsThePostedToastsBesideTheTick()
    {
        var world = new LoopWorld();

        await world.RunAsync();

        Assert.NotEqual(0, world.Notifications.Drains);
    }

    /// <summary>
    /// The rule the whole split exists for (SPEC §9): a run that does not come back must not
    /// push out the next read. The gate here is released by the second pass itself, so the only
    /// way to reach it is a loop that ticks while the agent is still working — an awaited drain
    /// stops at the first pass and the count stays at one.
    /// </summary>
    [Fact]
    public async Task SlowAgentRunDoesNotHoldUpTheNextTick()
    {
        var world = new LoopWorld();
        var secondPass = new TaskCompletionSource();
        world.Agents.Gate = secondPass.Task;
        world.Tick.OnStarted = pass =>
        {
            if (pass >= 2)
            {
                secondPass.TrySetResult();
            }
        };

        await world.RunAsync();

        Assert.True(world.Tick.Started >= 2, $"only {world.Tick.Started} tick(s) happened");
    }

    /// <summary>Cancellation ends the loop: no pass is entered after the token is cancelled.</summary>
    [Fact]
    public async Task NoTickStartsAfterCancellation()
    {
        var world = new LoopWorld();

        await world.RunAsync();

        Assert.Equal(Passes, world.Tick.Started);
    }

    /// <summary>
    /// And it ends the loop between passes, never inside one: a tick abandoned halfway would
    /// leave watermarks ahead of the rows they describe (SPEC §6).
    /// </summary>
    [Fact]
    public async Task CancellationDoesNotLeaveATickHalfDone()
    {
        var world = new LoopWorld();

        await world.RunAsync();

        Assert.Equal(world.Tick.Started, world.Tick.Completed);
    }

    /// <summary>
    /// One bad pass is not the end of the watcher: it runs from logon to logoff, and a process
    /// that dies on the first unhappy answer would be silently absent for the rest of the day.
    /// </summary>
    [Fact]
    public async Task TickThatThrowsIsFollowedByAnotherTick()
    {
        var world = new LoopWorld();
        world.Tick.Fails = pass => pass == 1 ? new HttpRequestException("rooms.get went nowhere") : null;

        await world.RunAsync();

        Assert.True(world.Tick.Started >= 2, "the loop stopped at the failing tick");
    }

    /// <summary>
    /// And the reason is in the log, or a watcher that quietly fails every pass looks exactly
    /// like a watcher with nothing to do (SPEC §2).
    /// </summary>
    [Fact]
    public async Task ReasonAFailingTickFailedGoesToTheLog()
    {
        var world = new LoopWorld();
        world.Tick.Fails = pass => pass == 1 ? new HttpRequestException("rooms.get went nowhere") : null;

        await world.RunAsync();

        Assert.Contains(
            world.Log.Messages,
            message => message.Contains("rooms.get went nowhere", StringComparison.Ordinal));
    }

    /// <summary>
    /// The host of SPEC §9 assembled over stubs, ended by cancelling after
    /// <see cref="Passes"/> pauses.
    /// </summary>
    private sealed class LoopWorld
    {
        private readonly CancellationTokenSource _stop = new();
        private readonly WatcherSettings _settings;

        public LoopWorld(WatcherSettings? settings = null)
        {
            _settings = settings ?? new WatcherSettings();
            Delay = new PacingDelay(_stop, Passes);
        }

        public StubWatcherTick Tick { get; } = new();

        public StubAgentQueue Agents { get; } = new();

        public PacingDelay Delay { get; }

        public CollectingLog Log { get; } = new();

        /// <summary>The toast queue of SPEC §2, drained beside the tick like the agent queue.</summary>
        public RecordingNotifier Notifications { get; } = new();

        public async Task RunAsync()
        {
            using var watchdog = new CancellationTokenSource(Watchdog);
            using var either = CancellationTokenSource.CreateLinkedTokenSource(
                _stop.Token, watchdog.Token);

            var loop = new WatcherLoop(Tick, Agents, Delay, _settings, Log, Notifications);

            try
            {
                await loop.RunAsync(either.Token);
            }
            catch (OperationCanceledException)
            {
                // Ending on cancellation is the ordinary way out; whether it comes back or
                // throws is not what these tests are about.
            }
        }
    }
}
