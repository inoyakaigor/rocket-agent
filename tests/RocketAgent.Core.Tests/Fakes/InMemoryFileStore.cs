namespace RocketAgent.Core.Tests.Fakes;

/// <summary>The <c>files</c> table without SQLite (SPEC §4, §8).</summary>
internal sealed class InMemoryFileStore : IFileStore
{
    private readonly Dictionary<string, CachedFile> _files = new(StringComparer.Ordinal);
    private readonly List<string> _order = [];

    /// <summary>Every registered row, in registration order.</summary>
    public IReadOnlyList<CachedFile> All => _order.Select(id => _files[id]).ToList();

    public CachedFile? Find(string fileId) =>
        _files.TryGetValue(fileId, out var file) ? file : null;

    public IReadOnlyList<CachedFile> ForMessage(string messageId) =>
        All.Where(file => file.MessageId == messageId).ToList();

    /// <summary>
    /// SPEC §8: registration keeps its hands off the two download marks. The delta cannot tell a
    /// new message from an edited one, so a re-registered attachment must not un-download a file
    /// that is already on disk.
    /// </summary>
    public void Register(CachedFile file)
    {
        if (_files.TryGetValue(file.FileId, out var existing))
        {
            _files[file.FileId] = file with
            {
                LocalPath = existing.LocalPath,
                DownloadedAt = existing.DownloadedAt,
            };

            return;
        }

        _files[file.FileId] = file;
        _order.Add(file.FileId);
    }

    public void MarkDownloaded(string fileId, string localPath, DateTimeOffset downloadedAt) =>
        _files[fileId] = _files[fileId] with { LocalPath = localPath, DownloadedAt = downloadedAt };
}
