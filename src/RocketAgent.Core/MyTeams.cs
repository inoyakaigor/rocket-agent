namespace RocketAgent.Core;

/// <summary>
/// The user's own teams, read from <c>GET /api/v1/teams.list</c> with <c>count=0</c> (SPEC §5).
/// The list is re-read once an hour, so that being added to a new team starts to count by
/// itself and being removed from one stops counting by itself, as in the official client and
/// without a restart (SPEC §9).
/// </summary>
public sealed class MyTeams
{
    /// <summary>
    /// SPEC §5, §9: once an hour. Not a <c>settings.ini</c> value — the period is fixed by the
    /// spec, and the only thing a knob here could buy is a slower reaction to a membership
    /// change or a request per minute for a list that changes a few times a year.
    /// </summary>
    public static readonly TimeSpan RefreshPeriod = TimeSpan.FromHours(1);

    private readonly IRocketServer _server;
    private readonly IClock _clock;
    private readonly ILogSink? _log;

    /// <summary>
    /// The last list the server actually handed over. <c>null</c> means it never did — and that
    /// is a different state from "the user is in no team", which is an empty list (SPEC §5).
    /// </summary>
    private IReadOnlyList<TeamRef>? _teams;

    /// <summary>When <c>teams.list</c> was last attempted, successfully or not.</summary>
    private DateTimeOffset? _readAt;

    /// <summary>
    /// The sink is optional because a refusal of <c>teams.list</c> is reported and not raised
    /// (SPEC §5), and the callers that only ask for the list have nowhere to report it to.
    /// </summary>
    public MyTeams(IRocketServer server, IClock clock, ILogSink? log = null)
    {
        _server = server;
        _clock = clock;
        _log = log;
    }

    /// <summary>
    /// The list as it stands now: the answer already in hand while it is younger than
    /// <see cref="RefreshPeriod"/>, a fresh <c>teams.list</c> once it is older. Inside the hour
    /// there is no second request — the clock is injected precisely so that this is testable
    /// without waiting an hour.
    /// </summary>
    public async Task<IReadOnlyList<TeamRef>> CurrentAsync(CancellationToken cancellationToken = default)
    {
        var now = _clock.UtcNow;
        if (_readAt is { } readAt && now - readAt < RefreshPeriod)
        {
            return _teams ?? [];
        }

        // SPEC §5: the attempt is remembered whether it succeeded or not, so that the hourly
        // list costs one request an hour even while the endpoint is refusing. Remembering only
        // the successes would turn a refusal into a request per team mention.
        _readAt = now;

        try
        {
            _teams = await _server.GetTeamsAsync(cancellationToken);
        }
        catch (Exception failure) when (!cancellationToken.IsCancellationRequested)
        {
            // SPEC §5: a refused teams.list does not empty the list — the last one successfully
            // received stands, an hour stale already and none the worse for a little more.
            // Reading a refusal as "no teams" would quietly stop noticing @CRM, the worst
            // outcome available. With no list ever received, team mentions simply do not fire,
            // and that is written to the log.
            _log?.Write(
                LogLevel.Warning,
                _teams is null
                    ? $"teams.list refused and no list was ever received, team mentions will not fire: {failure.Message}"
                    : $"teams.list refused, keeping the {_teams.Count} teams last received: {failure.Message}");
        }

        return _teams ?? [];
    }
}
