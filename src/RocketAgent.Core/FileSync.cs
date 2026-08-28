using System.Text.Json;

namespace RocketAgent.Core;

/// <summary>
/// Attachments, SPEC §8. Two entry points and one rule between them: a file is registered
/// whenever its message is written, and downloaded either right away — when the message
/// concerns the user personally — or lazily, on the first <c>get_file</c>.
/// </summary>
public sealed class FileSync
{
    private readonly IRocketServer _server;
    private readonly IFileStore _files;
    private readonly IClock _clock;
    private readonly string _appDataRoot;

    /// <summary>
    /// The root is passed in rather than read off the environment, so nothing here can reach
    /// the real <c>%APPDATA%</c> by accident (SPEC §2).
    /// </summary>
    public FileSync(IRocketServer server, IFileStore files, IClock clock, string appDataRoot)
    {
        _server = server;
        _files = files;
        _clock = clock;
        _appDataRoot = appDataRoot;
    }

    /// <summary>
    /// The file half of writing a message (SPEC §8): every attachment of
    /// <paramref name="message"/> is registered in <c>files</c> — always, whatever its
    /// <c>mentions_me</c> says — and downloaded on the spot only when that mark is
    /// <see cref="MentionsMeState.Personal"/>. An announcement to the whole channel and a
    /// message that concerns nobody stay lazy: registering is cheap and downloading is not, and
    /// the mark is exactly the line SPEC §8 draws between the two.
    /// </summary>
    public async Task WriteAsync(CachedMessage message, CancellationToken cancellationToken = default)
    {
        var attachments = Attachments(message);

        // SPEC §8: every row first, every download afterwards. Registration happens on every
        // write of the message and a download does not, so a refusal on the first attachment
        // must not cost the second one its row.
        foreach (var attachment in attachments)
        {
            _files.Register(attachment);
        }

        if (message.MentionsMe != MentionsMeState.Personal)
        {
            // SPEC §8, §9: only a personal address is "сообщение касается пользователя". An
            // announcement to the whole channel counts without being addressed to him, and
            // downloading every attachment of every one of them would undo the lazy half of §8.
            return;
        }

        foreach (var attachment in attachments)
        {
            await DownloadAsync(attachment, cancellationToken);
        }
    }

    /// <summary>
    /// <c>get_file(file_id)</c> (SPEC §11): the path to the local file, downloading it first when
    /// there is none. A file on disk that no row claims counts as absent and is fetched again
    /// (SPEC §8), so the answer is never a path to bytes we cannot vouch for. An unregistered
    /// <paramref name="fileId"/> is refused — an empty path would read as "there is no such
    /// attachment" and as "it is not downloaded" at once.
    /// </summary>
    public Task<string> EnsureLocalAsync(string fileId, CancellationToken cancellationToken = default)
    {
        var file = _files.Find(fileId)
            ?? throw new InvalidOperationException(
                $"attachment '{fileId}' is not registered in the cache, there is nothing to fetch");

        // SPEC §8: a file on disk without a row in the database counts as absent and is fetched
        // again. The row is therefore asked first and the disk only confirms it — bytes nobody
        // recorded could be a half-written download of a previous run, and handing those over
        // would pass off content we never checked as the attachment.
        return file.LocalPath is { } local && File.Exists(local)
            ? Task.FromResult(local)
            : DownloadAsync(file, cancellationToken);
    }

    /// <summary>
    /// The bytes first, the two columns after — in that order and never the other way round
    /// (SPEC §8). A refusal part-way through leaves neither half a file on disk nor a
    /// <c>local_path</c> pointing at one: the next run has to see the attachment as honestly
    /// absent, which is the only thing that makes "перекачивается" work.
    /// </summary>
    private async Task<string> DownloadAsync(CachedFile file, CancellationToken cancellationToken)
    {
        // The name goes out to the server as it was stored — the request has to match the name
        // the server holds (SPEC §8, §12.6) — and lands on disk sanitised, see OnDisk below.
        var path = CachePaths.AttachmentFile(_appDataRoot, file.FileId, OnDisk(file.Name));

        // Asked for before the folder is created, so a refused download leaves not even the
        // empty directory standing in for the file (SPEC §8).
        await using var source = await _server.DownloadFileAsync(file.FileId, file.Name, cancellationToken);

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        try
        {
            await using var target = File.Create(path);
            await source.CopyToAsync(target, cancellationToken);
        }
        catch
        {
            Discard(path);
            throw;
        }

        // SPEC §8: local_path and downloaded_at are filled after the successful write to disk.
        _files.MarkDownloaded(file.FileId, path, _clock.UtcNow);
        return path;
    }

    /// <summary>
    /// Removes what a broken write left behind. A file of the wrong length is worse here than no
    /// file at all: with no row to claim it, nothing would ever tell it apart from a complete
    /// download, and SPEC §8 answers the absent case with a re-download.
    /// </summary>
    private static void Discard(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
            // The download has already failed; what the caller is told about is that failure.
        }
    }

    /// <summary>
    /// SPEC §8: the name is sanitised on disk and kept as it came in the database. The measured
    /// attachment name carries a colon — <c>Clipboard - 25 июня 2026 г., 9:24.png</c> (§12.6) —
    /// and Windows will not have one in a file name, so every character the file system rejects
    /// becomes an underscore. The column keeps the name the server sent, because that is the name
    /// a human recognises the file by, and <c>local_path</c> says where it actually landed.
    /// </summary>
    private static string OnDisk(string name)
    {
        var forbidden = Path.GetInvalidFileNameChars();

        return string.Concat(name.Select(character =>
            Array.IndexOf(forbidden, character) < 0 ? character : '_'));
    }

    /// <summary>
    /// The attachments of a message, read out of <see cref="CachedMessage.Raw"/> — the only place
    /// they exist, since SPEC §4 gives them no column. A file is told from a quote (SPEC §7) by
    /// its <c>title_link</c>: a quote carries <c>message_link</c> and no file behind it.
    ///
    /// Both the id and the name come out of that link, the name URL-encoded, exactly as measured
    /// in §12.6 — which is why the column holds the decoded name and not <c>%D0%9E%D1%82…</c>.
    /// </summary>
    private static IReadOnlyList<CachedFile> Attachments(CachedMessage message)
    {
        var files = new List<CachedFile>();

        using var document = JsonDocument.Parse(message.Raw);
        if (!document.RootElement.TryGetProperty("attachments", out var attachments)
            || attachments.ValueKind != JsonValueKind.Array)
        {
            return files;
        }

        foreach (var attachment in attachments.EnumerateArray())
        {
            if (attachment.ValueKind != JsonValueKind.Object
                || Text(attachment, "title_link") is not { } link
                || !link.StartsWith(RocketEndpoints.FileUploadPrefix, StringComparison.Ordinal))
            {
                continue;
            }

            var tail = link[RocketEndpoints.FileUploadPrefix.Length..];
            var separator = tail.IndexOf('/', StringComparison.Ordinal);

            // A link with nothing after the id names no file, and a row with an empty name has
            // nowhere to land on disk (SPEC §2).
            if (separator <= 0 || separator == tail.Length - 1)
            {
                continue;
            }

            files.Add(new CachedFile
            {
                FileId = tail[..separator],
                MessageId = message.Id,
                RoomId = message.RoomId,
                Name = Uri.UnescapeDataString(tail[(separator + 1)..]),

                // SPEC §4: the two columns the measured shape of §12.6 fills. Absent on an
                // attachment that carries neither, and nothing here invents a value for them.
                Mime = Text(attachment, "image_type"),
                Size = Number(attachment, "image_size"),
            });
        }

        return files;
    }

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static long? Number(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number
            ? value.GetInt64()
            : null;
}
