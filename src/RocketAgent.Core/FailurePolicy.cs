namespace RocketAgent.Core;

/// <summary>
/// What the watcher does when a room's request fails (SPEC §5, §9). The consecutive-refusal
/// count lives here in memory and not in a column: SPEC §4 allows no column that is not
/// needed right now, and a count that survived a restart would only make a room that came
/// back reachable look refused.
/// </summary>
public sealed class FailurePolicy
{
    /// <summary>
    /// SPEC §5, §9: the third refusal in a row clears <c>accessible</c>. Only consecutive
    /// refusals count — a successful response resets it.
    /// </summary>
    public const int RefusalsBeforeInaccessible = 3;

    private readonly Dictionary<string, int> _refusals = new(StringComparer.Ordinal);
    private readonly IRoomStore _rooms;
    private readonly IClock _clock;
    private readonly IDelay _delay;
    private readonly ILogSink _log;

    public FailurePolicy(IRoomStore rooms, IClock clock, IDelay delay, ILogSink log)
    {
        _rooms = rooms;
        _clock = clock;
        _delay = delay;
        _log = log;
    }

    /// <summary>How many refusals in a row this room has now — refusals only (SPEC §5).</summary>
    public int RefusalsOf(string roomId) => _refusals.TryGetValue(roomId, out var count) ? count : 0;

    /// <summary>A room finished its tick without a failure, so its refusal run ends (SPEC §5).</summary>
    public void RoomSucceeded(string roomId) => _refusals.Remove(roomId);

    /// <summary>
    /// A room that had disappeared from <c>rooms.get</c> showed up again, so <c>accessible</c>
    /// returns to one (SPEC §4) and the run that cleared it is over. Without this the count would
    /// still stand at three and the next single refusal would clear the flag again.
    /// </summary>
    public void RoomCameBack(string roomId) => _refusals.Remove(roomId);

    /// <summary>
    /// Applies the SPEC §5 table. A refusal of access raises the room's count and may clear
    /// <c>accessible</c>; <c>429</c> pauses until <c>Retry-After</c>, or until
    /// <c>X-Ratelimit-Reset</c> when there is none; <c>5xx</c>, a network failure and a timeout
    /// only skip the tick. In none of the cases does a watermark move — the caller has written
    /// nothing yet, and the next tick starts from the same place.
    /// </summary>
    public async Task RoomFailedAsync(
        string roomId,
        Exception failure,
        CancellationToken cancellationToken = default)
    {
        var kind = RocketFailure.Classify(failure);
        _log.Write(LogLevel.Warning, $"room {Describe(roomId)} tick failed as {kind}: {failure.Message}");

        switch (kind)
        {
            case ServerFailureKind.AccessRefused:
                RaiseRefusalCount(roomId);
                break;

            case ServerFailureKind.RateLimited:
                await PauseAsync(failure, cancellationToken);
                break;

            case ServerFailureKind.Unavailable:
                // SPEC §5: the tick over this room is skipped and the refusal counter is left
                // alone. A burst of these must not push live rooms out of the rotation.
                break;
        }
    }

    private void RaiseRefusalCount(string roomId)
    {
        var count = RefusalsOf(roomId) + 1;
        _refusals[roomId] = count;

        if (count < RefusalsBeforeInaccessible)
        {
            return;
        }

        // SPEC §4, §9: the room drops out of steps 2–3 so it stops costing one guaranteed-wrong
        // request a minute. Its cache stays readable — the row is never removed.
        var room = _rooms.Find(roomId);
        if (room is null)
        {
            return;
        }

        _rooms.Save(room with { Accessible = false });
        _log.Write(LogLevel.Warning, $"room {Describe(roomId)} marked inaccessible after {count} refusals in a row");
    }

    /// <summary>
    /// The room as a log line names it: the id, and after it the name the human knows
    /// (SPEC §4, §12.18). The id alone is what every line here used to carry, and reading one
    /// meant opening the database to find out which room the watcher had been knocking at.
    /// A room the table does not know is named by its id — there is nothing else to say.
    /// </summary>
    private string Describe(string roomId) =>
        _rooms.Find(roomId)?.DisplayName is { } name ? $"{roomId} ({name})" : roomId;

    /// <summary>
    /// SPEC §5: on <c>429</c> the pause is <c>Retry-After</c> when the server sent it, and the
    /// moment in <c>X-Ratelimit-Reset</c> otherwise. Neither header means nothing to wait for.
    /// </summary>
    private Task PauseAsync(Exception failure, CancellationToken cancellationToken)
    {
        if (failure is not RocketRequestFailed request)
        {
            return Task.CompletedTask;
        }

        var pause = request.RetryAfter
            ?? (request.RateLimitReset is { } reset ? reset - _clock.UtcNow : null);

        return pause is { } duration && duration > TimeSpan.Zero
            ? _delay.DelayAsync(duration, cancellationToken)
            : Task.CompletedTask;
    }
}
