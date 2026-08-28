namespace RocketAgent.Core;

/// <summary>
/// The two connection settings SPEC §1 names outright. They are reported as a value because
/// <c>busy_timeout</c> lives on the connection and not in the file, so it cannot be observed
/// by opening the database again.
/// </summary>
public sealed record CachePragmas
{
    /// <summary><c>PRAGMA journal_mode</c> — <c>wal</c> (SPEC §1).</summary>
    public required string JournalMode { get; init; }

    /// <summary><c>PRAGMA busy_timeout</c> — how long the second writer waits (SPEC §1).</summary>
    public required int BusyTimeoutMs { get; init; }
}
