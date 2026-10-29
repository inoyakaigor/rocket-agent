namespace RocketAgent.Core;

/// <summary>
/// The SPEC §5 table as one function. It exists on its own because the mistake it prevents is
/// cheap to make and invisible once made: a burst of <c>429</c> read as refusals would push
/// three live rooms out of the rotation, and only another <c>rooms.get</c> would bring them
/// back — with the messages of that window already lost.
/// </summary>
public static class RocketFailure
{
    /// <summary>The <c>errorType</c> that marks a refusal of access (SPEC §5, §7, §12.11).</summary>
    public const string NotAllowed = "error-not-allowed";

    /// <summary>
    /// The <c>errorType</c> of a room the server will not admit to having: deleted, or one the
    /// user was thrown out of (SPEC §5). Not a transient failure and never one that passes by
    /// itself, so it sits in the same row of the table as <see cref="NotAllowed"/>.
    /// </summary>
    public const string RoomNotFound = "error-room-not-found";

    /// <summary>
    /// Sorts a failure into the SPEC §5 table. Transport failures — a dropped connection, a
    /// timeout — are <see cref="ServerFailureKind.Unavailable"/>, the same as <c>5xx</c>.
    /// </summary>
    public static ServerFailureKind Classify(Exception failure)
    {
        if (failure is not RocketRequestFailed request)
        {
            // SPEC §5: a network failure and a timeout share the row with 5xx — skip the tick,
            // touch no counter.
            return ServerFailureKind.Unavailable;
        }

        return request switch
        {
            { Status: 429 } => ServerFailureKind.RateLimited,
            { Status: 403 } => ServerFailureKind.AccessRefused,
            // docs/bugs/42: a room the server denies the existence of answers the same 400 as a
            // room it refuses us, and going on asking costs the same request a minute forever.
            // The three-in-a-row rule is what keeps a wrong kind (docs/bugs/41) from being read
            // as a dead room: a room whose tail still answers resets the count every tick.
            { Status: 400, ErrorType: NotAllowed or RoomNotFound } => ServerFailureKind.AccessRefused,

            // SPEC §5, last row: anything else, including a 400 without errorType, is a refusal
            // of service. Not a stub but a choice towards safety — being wrong about "we skipped
            // a tick for nothing" costs a minute, being wrong about "we shut a room down for
            // nothing" costs silence until restart.
            _ => ServerFailureKind.Unavailable,
        };
    }
}
