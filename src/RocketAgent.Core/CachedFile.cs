namespace RocketAgent.Core;

/// <summary>
/// One row of the <c>files</c> table (SPEC §4, §8). An attachment is registered on every write
/// of its message, whether or not the message concerns the user, so a row exists long before
/// anything is downloaded — which is what <see cref="LocalPath"/> being nullable means.
/// </summary>
public sealed record CachedFile
{
    public required string FileId { get; init; }

    public required string MessageId { get; init; }

    public required string RoomId { get; init; }

    /// <summary>
    /// The original file name, decoded. It travels URL-encoded inside the attachment's link
    /// (SPEC §8, §12.6), and the encoded form is not a name a human or a file system wants.
    /// </summary>
    public required string Name { get; init; }

    public string? Mime { get; init; }

    public long? Size { get; init; }

    /// <summary>
    /// <c>null</c> = not downloaded yet (SPEC §4). Written only after the bytes are on disk, and
    /// it is the only claim that the file is there: a file on disk without this column is
    /// counted as absent and fetched again (SPEC §8).
    /// </summary>
    public string? LocalPath { get; init; }

    /// <summary>When the successful write to disk happened; <c>null</c> alongside <see cref="LocalPath"/>.</summary>
    public DateTimeOffset? DownloadedAt { get; init; }
}
