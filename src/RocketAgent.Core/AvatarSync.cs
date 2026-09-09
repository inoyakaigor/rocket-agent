namespace RocketAgent.Core;

/// <summary>
/// The picture of whoever a toast is about (SPEC §2, §5), kept on disk beside the attachments.
///
/// Measured on the live server before this was written, and every rule below comes from one of
/// those measurements: the answer is <c>image/png</c> or <c>image/jpeg</c> depending on what the
/// person uploaded; <c>?format=&amp;size=</c> is ignored byte for byte, so no resizing is asked
/// for; there is no <c>ETag</c> to revalidate cheaply with, only <c>Last-Modified</c> and
/// <c>Cache-Control: max-age=3600</c>; and a username nobody has answers <b>500</b> rather than
/// 404, which makes "refused" the ordinary case rather than the exceptional one.
/// </summary>
public sealed class AvatarSync
{
    /// <summary>
    /// How long a face is believed. The server suggests an hour, and a day is deliberately
    /// longer: a wrong avatar for a few hours costs nothing, and a request per toast in a busy
    /// chat costs a request per message for a picture that changes twice a year.
    /// </summary>
    public static readonly TimeSpan Freshness = TimeSpan.FromDays(1);

    /// <summary>
    /// When each key was last fetched. In the instance and not in a column, for the reason SPEC
    /// §4 gives for the refusal count and the hour of <c>teams.list</c>: the fact is only needed
    /// between two toasts. A restart fetches each face once more, which is a request per person
    /// who wrote that day.
    ///
    /// Deliberately not the file's own timestamp: that is the real clock, and this client puts
    /// time behind <see cref="IClock"/> so that a test can move it. A modification time would
    /// also lie the moment the cache is copied or restored.
    /// </summary>
    private readonly Dictionary<string, (string Path, DateTimeOffset At)> _fetched = new(StringComparer.Ordinal);

    private readonly IRocketServer _server;
    private readonly IClock _clock;
    private readonly ILogSink _log;
    private readonly string _appDataRoot;

    public AvatarSync(IRocketServer server, IClock clock, ILogSink log, string appDataRoot)
    {
        _server = server;
        _clock = clock;
        _log = log;
        _appDataRoot = appDataRoot;
    }

    /// <summary>
    /// The picture for this key on disk, fetching it if it is missing or a day old.
    ///
    /// Never throws and returns <c>null</c> instead: SPEC §2 says a toast that cannot be shown
    /// is worse than a toast without decoration, and an avatar is decoration. A deleted account
    /// answers 500 on every toast about it, so this path is walked in ordinary use.
    /// </summary>
    public async Task<string?> PathAsync(string key, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return null;
        }

        if (_fetched.TryGetValue(key, out var known)
            && _clock.UtcNow - known.At < Freshness
            && File.Exists(known.Path))
        {
            return known.Path;
        }

        try
        {
            var (bytes, contentType) = await _server.DownloadAvatarAsync(key, cancellationToken);
            var path = CachePaths.AvatarFile(_appDataRoot, OnDisk(key), Extension(contentType));

            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllBytesAsync(path, bytes, cancellationToken);

            _fetched[key] = (path, _clock.UtcNow);
            return path;
        }
        catch (Exception failure) when (!cancellationToken.IsCancellationRequested)
        {
            // The reason, once, at debug: a face that will not load is not worth a warning a
            // minute, and the toast goes up regardless.
            _log.Write(LogLevel.Debug, $"no avatar for '{key}': {failure.Message}");
            return null;
        }
    }

    /// <summary>
    /// The key as a file name. A room's key carries a slash — it is part of the request path and
    /// cannot be sanitised there — so it is folded here, along with anything else the file system
    /// refuses, exactly as an attachment name is (SPEC §8).
    /// </summary>
    private static string OnDisk(string key)
    {
        var forbidden = Path.GetInvalidFileNameChars();

        return string.Concat(key.Select(character =>
            Array.IndexOf(forbidden, character) < 0 && character != '/' ? character : '-'));
    }

    /// <summary>
    /// The extension the content type asks for. Not a guess: the same workspace answered png for
    /// one person and jpeg for another, and the toast tools read the file rather than our opinion
    /// of what is in it.
    /// </summary>
    private static string Extension(string? contentType) =>
        contentType?.Contains("jpeg", StringComparison.OrdinalIgnoreCase) == true ? ".jpg" : ".png";
}
