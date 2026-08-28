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
    /// <paramref name="tick"/> is step 1–7 of SPEC §9, <paramref name="agents"/> is §10.
    /// </summary>
    public WatcherLoop(
        IWatcherTick tick,
        IAgentQueue agents,
        IDelay delay,
        WatcherSettings settings,
        ILogSink log)
    {
        _tick = tick;
        _agents = agents;
        _delay = delay;
        _settings = settings;
        _log = log;
    }

    /// <summary>
    /// Ticks until the token is cancelled. A tick that throws is logged and the loop goes on:
    /// one bad room, or one bad answer, may not take the watcher down until the next logon
    /// (SPEC §9). Cancellation ends the loop between ticks and never in the middle of one —
    /// a half-applied tick would leave watermarks ahead of the rows they describe.
    /// </summary>
    public async Task RunAsync(CancellationToken cancellationToken = default)
    {
        var pause = TimeSpan.FromSeconds(_settings.PollSeconds);

        // The run of SPEC §10 started by the pass before this one, still going or already
        // finished. One at a time: two drains at once would put two `claude -p` on the machine
        // for the same queue and classify the same row twice.
        Task? draining = null;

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
            await _agents.RunPendingAsync(cancellationToken);
            await _agents.RunDigestsAsync(cancellationToken);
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
