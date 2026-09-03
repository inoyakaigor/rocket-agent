namespace RocketAgent.Core;

/// <summary>
/// What the tick (SPEC §9, step 5) and the agent steps (SPEC §10) hand a toast to.
///
/// <see cref="Post"/> is deliberately not a <see cref="Task"/>: SPEC §2 has the toast sent
/// outside the read tick, and a producer that could await the showing would be a producer that
/// can be held up by it. Showing what was posted is <see cref="DrainAsync"/>, which the host runs
/// beside the loop exactly as it runs the agent queue.
/// </summary>
public interface INotifier
{
    /// <summary>Hands one toast over and returns at once.</summary>
    void Post(Notification notification);

    /// <summary>
    /// Shows everything posted since the last drain. Never throws: a missing notification tool is
    /// a line in the log and not a refusal (SPEC §2) — a skipped toast is an inconvenience, a
    /// stopped collector is lost messages.
    /// </summary>
    Task DrainAsync(CancellationToken cancellationToken = default);
}
