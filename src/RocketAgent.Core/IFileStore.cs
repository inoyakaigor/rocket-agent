namespace RocketAgent.Core;

/// <summary>Access to the <c>files</c> table (SPEC §4, §8).</summary>
public interface IFileStore
{
    /// <summary>The row of one attachment; <c>null</c> when nobody registered it.</summary>
    CachedFile? Find(string fileId);

    /// <summary>Every attachment registered for a message, in the order they were declared.</summary>
    IReadOnlyList<CachedFile> ForMessage(string messageId);

    /// <summary>
    /// Registers the attachment of a message being written (SPEC §8). Registration is not a
    /// download: the two marks of <see cref="CachedFile.LocalPath"/> and
    /// <see cref="CachedFile.DownloadedAt"/> are not part of what this writes, so a message
    /// coming back edited through the delta cannot un-download a file that is already on disk.
    /// </summary>
    void Register(CachedFile file);

    /// <summary>
    /// Marks the file as present, after the bytes are on disk and never before (SPEC §8).
    /// </summary>
    void MarkDownloaded(string fileId, string localPath, DateTimeOffset downloadedAt);
}
