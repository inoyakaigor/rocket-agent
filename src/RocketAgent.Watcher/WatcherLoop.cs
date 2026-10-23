namespace RocketAgent.Watcher;

using RocketAgent.Core;

/// <summary>
/// The long-lived half of SPEC §9: a tick every <c>poll_seconds</c>, and the queue of §10
/// carried out beside it.
///
/// Beside and not inside. SPEC §9 gives the tick the queueing alone, so the loop keeps the two
/// halves apart: a run that takes <c>claude -p</c> ten minutes may not push the next
/// <c>rooms.get</c> ten minutes out, or a single slow room would stop every other room from
/// being read at all.
///
/// The pause goes through <see cref="IDelay"/> and never through a real sleep, so the cadence
/// is observable from a test.
/// </summary>
public sealed class WatcherLoop
{
    private readonly IWatcherTick _tick;
    private readonly IAgentQueue _agents;
    private readonly IDelay _delay;
    private readonly WatcherSettings _settings;
    private readonly ILogSink _log;

    /// <summary>
    /// The toast queue of SPEC §2, shown beside the tick and never inside it: the system tool
    /// costs about half a second, and the read cadence may not pay for it.
    /// </summary>
    private readonly INotifier? _notifier;

    /// <summary>
    /// <paramref name="tick"/> is step 1–7 of SPEC §9, <paramref name="agents"/> is §10.
    /// </summary>
    public WatcherLoop(
        IWatcherTick tick,
        IAgentQueue agents,
        IDelay delay,
        WatcherSettings settings,
        ILogSink log,
        INotifier? notifier = null)
    {
        _notifier = notifier;
        _tick = tick;
        _agents = agents;
        _delay = delay;
        _settings = settings;
        _log = log;
    }

    /// <summary>
    /// Recovers abandoned runs once, then ticks until the token is cancelled. A step that
    /// throws is logged and the loop goes on: one bad room, or one bad answer, may not take the
    /// watcher down until the next logon (SPEC §9). Cancellation ends the loop between ticks and
    /// never in the middle of one — a half-applied tick would leave watermarks ahead of the rows
    /// they describe.
    /// </summary>
    public async Task RunAsync(CancellationToken cancellationToken = default)
    {
        var pause = TimeSpan.FromSeconds(_settings.PollSeconds);

        // The run of SPEC §10 started by the pass before this one, still going or already
        // finished. One at a time: two drains at once would put two `claude -p` on the machine
        // for the same queue and classify the same row twice.
        Task? draining = null;

        // SPEC §2: the toasts posted by step 5 of §9 and by the runs of §10, shown beside the
        // tick and never inside it. A task of its own rather than a step of the drain above,
        // because a `claude -p` that takes ten minutes must not be what a toast waits for.
        Task? showing = null;

        // SPEC §10: before the first tick, and inside this loop's promise rather than beside
        // it. docs/bugs/38 — this step used to be awaited in the composition root, where a
        // failure had nothing to catch it: one row of agent_runs this build could not read took
        // the whole watcher down after the «started» line and before anything else, nine days
        // running, and the log of each attempt was that one line and nothing after.
        try
        {
            await _agents.RecoverAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return;
        }
        catch (Exception failure)
        {
            // Tidying up after a crash is worth doing and never worth not starting for: the
            // tick below collects, notices mentions and shows toasts whether or not a stale row
            // was cleared.
            _log.Write(
                LogLevel.Error,
                $"recovery of abandoned runs failed and was skipped: {failure.Message}");
        }

        // SPEC §2: the first tick happens at start and not after the first pause. The watcher
        // comes up at logon, and a minute of silence there is a minute of the day missed.
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await _tick.RunAsync(cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception failure)
            {
                // SPEC §9: the watcher runs from logon to logoff, so one unhappy answer is a
                // line in the log and not the end of the process. The reason is in the line
                // because a watcher failing every pass in silence looks exactly like a watcher
                // with nothing to do (SPEC §2).
                _log.Write(LogLevel.Error, $"tick failed and was skipped: {failure.Message}");
            }

            // SPEC §9, §10: started beside the loop and deliberately not awaited — this is the
            // whole reason the tick and the queue are two interfaces.
            if (draining is null || draining.IsCompleted)
            {
                draining = DrainAsync(cancellationToken);
            }

            // SPEC §2: one drain at a time here too — two would put two `notify-send` on the
            // screen for the same queue and show the same toast twice.
            if (showing is null || showing.IsCompleted)
            {
                showing = ShowAsync(cancellationToken);
            }

            try
            {
                await _delay.DelayAsync(pause, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }

        // Shutting down waits for the run that is already going, so a report half written to
        // agent_runs is not left behind by the process exiting under it. The token is already
        // cancelled by now, so this waits for the run to notice and stop rather than for
        // `claude -p` to finish on its own.
        if (draining is not null)
        {
            await draining;
        }

        if (showing is not null)
        {
            await showing;
        }
    }

    /// <summary>
    /// The toast queue of SPEC §2, drained beside the loop exactly as the agent queue is. Never
    /// throws for the same reason: it is started without being awaited, and the queue itself
    /// already turns a missing notification tool into a log line rather than a stop.
    ///
    /// A watcher assembled without a notifier shows nothing and says nothing here — the
    /// composition root always hands one over, and the parameter is optional only so the tests
    /// of the other rules of this loop do not have to.
    /// </summary>
    private async Task ShowAsync(CancellationToken cancellationToken)
    {
        if (_notifier is null)
        {
            return;
        }

        try
        {
            await _notifier.DrainAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            // Shutting the watcher down while a toast is on screen is the ordinary way out.
        }
        catch (Exception failure)
        {
            _log.Write(LogLevel.Error, $"toast queue failed and was skipped: {failure.Message}");
        }
    }

    /// <summary>
    /// Both reasons a run exists (SPEC §10) — the queue the tick filled, and the digest period
    /// which is checked per room inside the pipeline, so the host has to offer it every pass.
    ///
    /// Never throws: it is started without being awaited, and a failure escaping here would be
    /// an unobserved exception instead of a line a human can read.
    /// </summary>
    private async Task DrainAsync(CancellationToken cancellationToken)
    {
        try
        {
            // The queue is drained whatever `experimental_auto_triage` says: a row is pending
            // because somebody put it there, and `retry_run` is a person asking for a run
            // (SPEC §11). The switch is over the watcher's own initiative, not over the queue.
            await _agents.RunPendingAsync(cancellationToken);

            // A summary, on the other hand, is the watcher deciding by itself that a period is
            // over — the same initiative the tick's enqueue is behind, so the same key.
            if (_settings.ExperimentalAutoTriage)
            {
                await _agents.RunDigestsAsync(cancellationToken);
            }
        }
        catch (OperationCanceledException)
        {
            // Shutting the watcher down while an agent is running is the ordinary way out.
        }
        catch (Exception failure)
        {
            _log.Write(LogLevel.Error, $"agent queue failed and was skipped: {failure.Message}");
        }
    }
}
