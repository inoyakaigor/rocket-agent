namespace RocketAgent.Core;

/// <summary>
/// What a log line happened for (SPEC §2).
///
/// SPEC §9 pulls the three streams of the watcher apart in time on purpose — the tick queues a
/// run and moves on so that a slow <c>claude -p</c> cannot hold up reading the other rooms, and
/// showing toasts is a third task for the same reason. The log therefore interleaves them, and
/// without this it cannot answer "which tick and which message did this failed run come from".
/// That question came up for real: forty-nine runs started inside one thirty-second window and
/// sorting them out meant joining <c>agent_runs</c> against <c>messages</c> by hand.
///
/// An id per reason, inherited by everything that grows out of it. A one-off like
/// <c>rooms.get</c> carries it once, which is a field's worth of noise against being able to ask
/// where a line came from.
///
/// Ambient rather than a parameter on <see cref="ILogSink.Write"/>: the alternative is threading
/// an argument through every call site in the client, and a parameter that fifty places have to
/// remember is a parameter fifty places will forget. <see cref="AsyncLocal{T}"/> follows the
/// <c>await</c>s of one reason and does not leak into another — which is why an agent run, which
/// outlives the tick that queued it, opens a scope of its own instead of borrowing one.
/// </summary>
public static class Trace
{
    private static readonly AsyncLocal<string?> Reason = new();

    /// <summary>The reason in force here, or <c>null</c> outside any.</summary>
    public static string? Current => Reason.Value;

    /// <summary>
    /// Marks everything logged until the scope is disposed. Readable rather than a guid — the
    /// log is read by a person, and <c>tick=417</c> answers the question a hex string only
    /// labels.
    /// </summary>
    public static IDisposable Begin(string id)
    {
        var restored = Reason.Value;
        Reason.Value = id;
        return new Scope(restored);
    }

    /// <summary>
    /// Puts the reason in front of a line. Here and not in each sink, so the three sinks cannot
    /// disagree about where it goes.
    /// </summary>
    public static string Mark(string message) =>
        Reason.Value is { } reason ? $"{reason} {message}" : message;

    /// <summary>
    /// Restores what was in force before, rather than clearing. Nesting is not used today, and
    /// clearing would work — but it would work by accident, and the day something nests, the
    /// outer reason would vanish from the rest of its own lines.
    /// </summary>
    private sealed class Scope : IDisposable
    {
        private readonly string? _restored;

        public Scope(string? restored) => _restored = restored;

        public void Dispose() => Reason.Value = _restored;
    }
}
