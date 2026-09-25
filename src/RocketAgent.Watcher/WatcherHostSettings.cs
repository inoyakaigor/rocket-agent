using System.Globalization;
using System.Text;

namespace RocketAgent.Watcher;

using RocketAgent.Core;

/// <summary>
/// The whole of <c>settings.ini</c> as the watcher needs it (SPEC §3): <c>[server]</c> for the
/// token, <c>[watcher]</c> for the cadence and the ceilings, <c>[agent]</c> plus every
/// <c>[category.*]</c> for the two steps of §10.
///
/// Unlike the reader, which reads two sections and leaves the rest alone, the watcher is the
/// process the whole file is written for — so a missing required key or a missing
/// <c>[agent]</c> section is a refusal at start, not a default nobody asked for.
/// </summary>
public sealed record WatcherHostSettings
{
    /// <summary>
    /// No byte order mark: the file is written by a human in an editor, and the same encoding
    /// the reader reads it with (SPEC §3, §11).
    /// </summary>
    private static readonly Encoding FileEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    public required ServerCredentials Credentials { get; init; }

    public required WatcherSettings Watcher { get; init; }

    /// <summary>
    /// <c>[agent]</c> and the categories. Not nullable: SPEC §10 makes the section mandatory
    /// exactly like the token, because working quietly "without agents" would switch off half
    /// of what the watcher is for.
    /// </summary>
    public required AgentSettings Agent { get; init; }

    /// <summary>
    /// Reads the file at <paramref name="path"/>. Every refusal is a
    /// <see cref="CacheUnavailableException"/> carrying the key or section that is missing —
    /// the message is the only thing that tells the human which line to fix.
    /// </summary>
    public static WatcherHostSettings Read(string path)
    {
        var values = Values(path);

        return new WatcherHostSettings
        {
            Credentials = new ServerCredentials
            {
                BaseUrl = Url(values, "server.url"),
                UserId = Text(values, "server.user_id"),
                Token = Text(values, "server.token"),
            },

            // SPEC §3: every one of these is required of the watcher. The reader may fall back
            // on a default for a key it does not own, but this is the process the file is
            // written for: a watcher silently polling on 60 when the file says 300 looks
            // exactly like a watcher polling on 300.
            Watcher = new WatcherSettings
            {
                PollSeconds = Number(values, "watcher.poll_seconds"),
                FreshnessSeconds = Number(values, "watcher.freshness_seconds"),
                BackfillPages = Number(values, "watcher.backfill_pages"),
                RecentDepth = Number(values, "watcher.recent_depth"),
                DeletesMinutes = Number(values, "watcher.deletes_minutes"),
                DigestHours = Number(values, "watcher.digest_hours"),
                DigestMax = Number(values, "watcher.digest_max"),
                OutputMaxChars = Number(values, "watcher.output_max_chars"),
                MessageMaxChars = Number(values, "watcher.message_max_chars"),

                // SPEC §3: optional, unlike everything above them. Each was added after the
                // section existed, so an absent key means "the behaviour from before it", and a
                // file written for an earlier build has to keep starting. A wrong value is still
                // a refusal — see Optional below.
                NotifyMaxAgeMinutes = Optional(values, "watcher.notify_max_age_minutes", Fallback.NotifyMaxAgeMinutes),
                QueueMaxAgeHours = Optional(values, "watcher.queue_max_age_hours", Fallback.QueueMaxAgeHours),
                ReaderMaxPages = Optional(values, "watcher.reader_max_pages", Fallback.ReaderMaxPages),
                SilenceMinutes = Optional(values, "watcher.silence_minutes", Fallback.SilenceMinutes),
                ExperimentalAutoTriage = Flag(
                    values,
                    "watcher.experimental_auto_triage",
                    Fallback.ExperimentalAutoTriage),
                NotifyKinds = Kinds(values, "watcher.notify_kinds"),

                // SPEC §3: optional, unlike everything above it. An empty list is the behaviour
                // the client had before the section existed, so a file without it is not a file
                // missing a key — and a required blacklist would refuse to start over a line
                // that says "nothing to ignore".
                IgnoredTeams = List(values, "mentions.ignore_teams"),
            },

            // SPEC §3, §10: the [agent] section and every [category.*] are parsed where the
            // free text of a description lives, so the `;` rule that holds for the numbers of
            // [watcher] is not carried over to a sentence that contains one.
            Agent = AgentSettings.Read(path),
        };
    }

    /// <summary>
    /// The <c>[server]</c> and <c>[watcher]</c> keys of the file, flattened to
    /// <c>section.key</c>. The <c>[category.*]</c> descriptions pass through here too and are
    /// cut at a <c>;</c> on the way — harmless, because nothing below reads them and
    /// <see cref="AgentSettings"/> parses the file again for itself.
    /// </summary>
    private static Dictionary<string, string> Values(string path)
    {
        if (!File.Exists(path))
        {
            throw new CacheUnavailableException(
                $"settings file '{path}' is missing — the watcher reads the layout of SPEC §2");
        }

        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var section = string.Empty;

        foreach (var raw in File.ReadAllLines(path, FileEncoding))
        {
            // SPEC §3 keeps a trailing `; comment` on the value lines of [watcher], so the
            // number stops where the comment starts.
            var line = raw.Split(';')[0].Trim();

            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                section = line[1..^1].Trim();
            }
            else if (line.IndexOf('=', StringComparison.Ordinal) is var at and > 0)
            {
                values[$"{section}.{line[..at].Trim()}"] = line[(at + 1)..].Trim();
            }
        }

        return values;
    }

    /// <summary>
    /// A comma-separated list, empty when the key is absent. Blanks are dropped rather than
    /// kept as an empty name that would match no team and be reported every start.
    /// </summary>
    private static IReadOnlyList<string> List(IReadOnlyDictionary<string, string> values, string key) =>
        values.TryGetValue(key, out var value)
            ? value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            : [];

    private static string Text(IReadOnlyDictionary<string, string> values, string key) =>
        values.TryGetValue(key, out var value) && value.Length > 0
            ? value
            : throw new CacheUnavailableException(
                $"settings.ini has no '{key}' — the watcher does not start without it (SPEC §3)");

    /// <summary>
    /// A malformed url is a refusal and never an exception thrown out of the process: SPEC §11
    /// wants a readable line on stderr, not a stack trace.
    /// </summary>
    private static Uri Url(IReadOnlyDictionary<string, string> values, string key) =>
        Uri.TryCreate(Text(values, key), UriKind.Absolute, out var url)
            ? url
            : throw new CacheUnavailableException($"settings.ini has an unusable '{key}' (SPEC §3)");

    /// <summary>
    /// The defaults of <see cref="WatcherSettings"/> itself, so an optional key below falls back
    /// on the same value the record declares and the two cannot drift apart.
    /// </summary>
    private static readonly WatcherSettings Fallback = new();

    /// <summary>
    /// A number that the file may leave out, but may not get wrong: a mistyped ceiling that
    /// quietly became the default is a ceiling nobody would notice was wrong (SPEC §3).
    /// </summary>
    private static int Optional(IReadOnlyDictionary<string, string> values, string key, int fallback) =>
        values.TryGetValue(key, out var value) && value.Length > 0
            ? Number(values, key)
            : fallback;

    /// <summary>
    /// A yes-or-no key. <c>true</c>/<c>false</c> as <see cref="bool.TryParse"/> reads them, and
    /// anything else is a refusal by the same rule as <see cref="Optional"/> — a switch over
    /// whether the client spends money on its own is the last place for a quiet fallback.
    /// </summary>
    private static bool Flag(IReadOnlyDictionary<string, string> values, string key, bool fallback)
    {
        if (!values.TryGetValue(key, out var value) || value.Length == 0)
        {
            return fallback;
        }

        return bool.TryParse(value, out var flag)
            ? flag
            : throw new CacheUnavailableException(
                $"settings.ini has a '{key}' that is not true or false: '{value}' (SPEC §3)");
    }

    /// <summary>
    /// The kinds of toast that are raised, as a comma-separated list (docs/bugs/26). An absent
    /// key means every kind — the behaviour from before it existed. A key written with nothing
    /// after it means none, and that is a state to be able to ask for: the client goes on
    /// reading, remembering and raising runs, it just stops interrupting.
    ///
    /// An unknown word is a refusal, by the same rule as a category's <c>mode</c>: a misspelt
    /// kind would silently turn a toast off, and a toast that is simply missing looks exactly
    /// like a message that never arrived (SPEC §2).
    /// </summary>
    private static IReadOnlyList<NotificationKind> Kinds(
        IReadOnlyDictionary<string, string> values,
        string key)
    {
        if (!values.TryGetValue(key, out var value))
        {
            return Fallback.NotifyKinds;
        }

        var kinds = new List<NotificationKind>();

        foreach (var word in value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (!NotificationKinds.TryParse(word, out var parsed))
            {
                throw new CacheUnavailableException(
                    $"settings.ini has an unknown kind '{word}' in '{key}' — one of "
                    + string.Join(", ", NotificationKinds.All.Select(NotificationKinds.ToRaw))
                    + " (SPEC §3)");
            }

            if (!kinds.Contains(parsed))
            {
                kinds.Add(parsed);
            }
        }

        return kinds;
    }

    private static int Number(IReadOnlyDictionary<string, string> values, string key) =>
        int.TryParse(
            Text(values, key),
            NumberStyles.Integer,
            CultureInfo.InvariantCulture,
            out var number)
            ? number
            : throw new CacheUnavailableException(
                $"settings.ini has a '{key}' that is not a number (SPEC §3)");
}
