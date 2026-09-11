using System.Globalization;

namespace RocketAgent.Reader;

using RocketAgent.Core;

/// <summary>
/// <c>settings.ini</c> of SPEC §3, in the two sections the reader needs: <c>[server]</c> for the
/// token and <c>[watcher]</c> for the ceilings of §11 and the freshness window of §6. The other
/// sections belong to the watcher and are not read here.
///
/// Public and not tucked inside the composition root on purpose: parsing a config is where a
/// silent mistake lives longest — a mistyped key that quietly falls back to a default looks
/// exactly like a working client.
/// </summary>
public sealed record ReaderSettings
{
    public required ServerCredentials Credentials { get; init; }

    public required WatcherSettings Watcher { get; init; }

    public static ReaderSettings Read(string path)
    {
        var values = Values(path);
        var defaults = new WatcherSettings();

        return new ReaderSettings
        {
            Credentials = new ServerCredentials
            {
                BaseUrl = Url(values, "server.url"),
                UserId = Text(values, "server.user_id"),
                Token = Text(values, "server.token"),
            },
            Watcher = new WatcherSettings
            {
                FreshnessSeconds = Number(values, "watcher.freshness_seconds", defaults.FreshnessSeconds),
                DeletesMinutes = Number(values, "watcher.deletes_minutes", defaults.DeletesMinutes),
                OutputMaxChars = Number(values, "watcher.output_max_chars", defaults.OutputMaxChars),
                MessageMaxChars = Number(values, "watcher.message_max_chars", defaults.MessageMaxChars),

                // SPEC §6, §11: how far back one operation may dig when the range asked for
                // begins below coverage (docs/bugs/13). The reader's key, not the watcher's —
                // it is the process with a person waiting at the other end.
                ReaderMaxPages = Number(values, "watcher.reader_max_pages", defaults.ReaderMaxPages),

                // SPEC §9: the reader marks messages too, on the tail it catches up, so it has
                // to read the same blacklist — otherwise the mark on one row would depend on
                // which of the two processes happened to write it.
                IgnoredTeams = List(values, "mentions.ignore_teams"),
            },
        };
    }

    private static Dictionary<string, string> Values(string path)
    {
        if (!File.Exists(path))
        {
            throw new CacheUnavailableException(
                $"settings file '{path}' is missing — run the watcher first, it writes the layout of SPEC §2");
        }

        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var section = string.Empty;

        foreach (var raw in File.ReadAllLines(path, CliSurface.OutputEncoding))
        {
            // SPEC §3 keeps a trailing `; comment` on the value lines of [watcher].
            var line = raw.Split(';')[0].Trim();

            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                section = line[1..^1].Trim();
            }
            else if (line.IndexOf('=', StringComparison.Ordinal) is var at and > 0)
            {
                // An unknown key is kept rather than rejected: the file is shared with the
                // watcher (SPEC §3), and the reader has no business failing over a key that is
                // not its own.
                values[$"{section}.{line[..at].Trim()}"] = line[(at + 1)..].Trim();
            }
        }

        return values;
    }

    private static IReadOnlyList<string> List(IReadOnlyDictionary<string, string> values, string key) =>
        values.TryGetValue(key, out var value)
            ? value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            : [];

    private static string Text(IReadOnlyDictionary<string, string> values, string key) =>
        values.TryGetValue(key, out var value) && value.Length > 0
            ? value
            : throw new CacheUnavailableException($"settings.ini has no '{key}' (SPEC §3)");

    /// <summary>
    /// A malformed url is a refusal and never an exception thrown out of the process: SPEC §11
    /// wants a readable line on stderr, not a stack trace.
    /// </summary>
    private static Uri Url(IReadOnlyDictionary<string, string> values, string key) =>
        Uri.TryCreate(Text(values, key), UriKind.Absolute, out var url)
            ? url
            : throw new CacheUnavailableException($"settings.ini has an unusable '{key}' (SPEC §3)");

    private static int Number(IReadOnlyDictionary<string, string> values, string key, int fallback) =>
        values.TryGetValue(key, out var value)
        && int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number)
            ? number
            : fallback;
}
