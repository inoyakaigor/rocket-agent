namespace RocketAgent.Core;

/// <summary>The <c>[watcher]</c> section of <c>settings.ini</c> (SPEC §3).</summary>
public sealed record WatcherSettings
{
    public int PollSeconds { get; init; } = 60;

    /// <summary>Deduplication window on the read path, not a cache policy (SPEC §6).</summary>
    public int FreshnessSeconds { get; init; } = 3;

    /// <summary>
    /// History pages per tick in total — for all rooms at once, not per room (SPEC §3, §6).
    /// </summary>
    public int BackfillPages { get; init; } = 1;

    /// <summary>Stop border for <see cref="RoomDepth.Recent"/>, in messages (SPEC §3, §12.10).</summary>
    public int RecentDepth { get; init; } = 200;

    /// <summary>How often the DELETED chain runs (SPEC §6).</summary>
    public int DeletesMinutes { get; init; } = 60;

    /// <summary>
    /// Period of the digest run over one room, in hours (SPEC §3, §10). Inside it a room that
    /// already had a pass gets no second one — the whole point of the summary is one call per
    /// room per period instead of one per message.
    /// </summary>
    public int DigestHours { get; init; } = 24;

    /// <summary>
    /// Ceiling on how many messages one digest run is handed (SPEC §3, §10). Cutting to it is
    /// stated in the report outright: shortening a summary in silence is a lie about how much
    /// of the period it covers.
    /// </summary>
    public int DigestMax { get; init; } = 300;

    /// <summary>Ceiling on one whole answer of the client, in characters (SPEC §3, §11).</summary>
    public int OutputMaxChars { get; init; } = 20_000;

    /// <summary>Ceiling on the body of one message inside an answer (SPEC §3, §11).</summary>
    public int MessageMaxChars { get; init; } = 4_000;
}
