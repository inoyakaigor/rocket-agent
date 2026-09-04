using System.Text.Json;

namespace RocketAgent.Core;

/// <summary>
/// Step 4 of the watcher loop (SPEC §9): the <c>mentions_me</c> mark of a message — three
/// states and not a flag, see <see cref="MentionsMeState"/>.
///
/// Decided by structural fields only — the kind of the room, the <c>mentions[]</c> array, and
/// the <c>replies[]</c> of a thread root. The text is never interpreted: that is the agent's
/// job, and a message reading <c>@CRM …</c> without the matching entry in <c>mentions[]</c>
/// does not count. Both arrays live in <see cref="CachedMessage.Raw"/> and
/// <see cref="ServerMessage.Raw"/>, because SPEC §4 gives them no column of their own and
/// leaves the parsing to the reader.
/// </summary>
public sealed class MentionsMe
{
    /// <summary>SPEC §12.20: the field that tells a team entry apart from a human one.</summary>
    private const string TeamType = "team";

    /// <summary>
    /// SPEC §9: <c>@all</c> and <c>@here</c> reach us as entries in <c>mentions[]</c> whose
    /// <c>_id</c> is the word itself and not a user id. They carry no <c>type</c>, so without
    /// naming them here they would fall in with the human mentions and be compared against the
    /// user's id — a comparison that can only ever answer "not mine", which is how an
    /// announcement to the whole channel would end up as state 0.
    /// </summary>
    private const string AllId = "all";

    private const string HereId = "here";

    private readonly MyTeams _teams;
    private readonly IMessageStore _messages;
    private readonly string _userId;
    private readonly WatcherSettings _settings;
    private readonly ILogSink _log;

    /// <summary>Names off the blacklist that matched no team, already reported once.</summary>
    private readonly HashSet<string> _reported = new(StringComparer.OrdinalIgnoreCase);

    public MentionsMe(
        MyTeams teams,
        IMessageStore messages,
        ServerCredentials credentials,
        WatcherSettings settings,
        ILogSink log)
        : this(teams, messages, credentials.UserId, settings, log)
    {
    }

    /// <summary>
    /// The same thing given the id alone. The mark is computed by the upsert (SPEC §6), and the
    /// writers of the cache hold the client rather than the credentials — the id then comes off
    /// <see cref="IRocketServer.UserId"/>.
    /// </summary>
    public MentionsMe(
        MyTeams teams,
        IMessageStore messages,
        string userId,
        WatcherSettings settings,
        ILogSink log)
    {
        _teams = teams;
        _messages = messages;
        _userId = userId;
        _settings = settings;
        _log = log;
    }

    /// <summary>
    /// The state of the mark for this message (SPEC §9, step 4).
    /// <see cref="MentionsMeState.Personal"/> on any one of the four structural grounds:
    /// <list type="bullet">
    /// <item>the room is of kind <c>d</c> — in a direct chat every message concerns him, even
    /// with an empty <c>mentions[]</c>;</item>
    /// <item><c>mentions[]</c> holds an entry whose <c>_id</c> is the user's own;</item>
    /// <item><c>mentions[]</c> holds an entry with <c>type='team'</c> whose <c>_id</c> is among
    /// the user's own teams (SPEC §12.20, §12.21) — compared character by character over the
    /// whole length, since a team's <c>_id</c> and its <c>roomId</c> can differ in the last
    /// character alone;</item>
    /// <item>the message carries a <c>tmid</c> whose root is in the cache and holds the user's
    /// id in its <c>replies[]</c> — a thread he takes part in (SPEC §12.20).</item>
    /// </list>
    /// A <c>tmid</c> whose root is not cached gives <see cref="MentionsMeState.None"/>: there is
    /// nowhere to learn the answer from, and guessing it is not allowed.
    ///
    /// <see cref="MentionsMeState.Everyone"/> on the fifth ground — an <c>@all</c> or an
    /// <c>@here</c> entry, addressed to the channel and not to him. The four personal grounds are
    /// weighed first, so a message that is both a personal mention and an <c>@all</c> is
    /// <see cref="MentionsMeState.Personal"/>: it is the personal address that decides what
    /// happens with the message (SPEC §9, steps 5–7), and the broader ground cannot take that
    /// away.
    /// </summary>
    public async Task<MentionsMeState> StateAsync(
        ServerMessage message,
        Room room,
        CancellationToken cancellationToken = default)
    {
        string? authorId;
        List<string> people;
        List<string> teams;
        bool everyone;

        using (var raw = JsonDocument.Parse(message.Raw))
        {
            authorId = ReadAuthorId(raw.RootElement);
            (people, teams, everyone) = ReadMentions(raw.RootElement);
        }

        // SPEC §9: the user's own message never counts, on none of the grounds, direct chats and
        // his own @all included — otherwise every line he types in a DM, and every announcement
        // he posts himself, would raise an agent on itself.
        if (authorId is not null && Same(authorId, _userId))
        {
            return MentionsMeState.None;
        }

        // SPEC §9: in a room of kind d every message concerns him, whatever mentions[] says.
        if (room.Kind == RoomKind.Direct)
        {
            return MentionsMeState.Personal;
        }

        if (people.Any(id => Same(id, _userId)))
        {
            return MentionsMeState.Personal;
        }

        if (teams.Count > 0)
        {
            // SPEC §5, §9: the list is read here and not on every message — a message without a
            // single team entry needs no teams.list, so an ordinary tick costs no extra request
            // and only the hourly one does. An @all is not a team entry and buys no request
            // either, which is what keeps the price of a tick where §6 counts it.
            var mine = Wanted(await _teams.CurrentAsync(cancellationToken));
            if (teams.Any(mentioned => mine.Any(team => Same(team.Id, mentioned))))
            {
                return MentionsMeState.Personal;
            }
        }

        if (TakesPartInThread(message))
        {
            return MentionsMeState.Personal;
        }

        return everyone ? MentionsMeState.Everyone : MentionsMeState.None;
    }

    /// <summary>
    /// Writes the message into the cache with <c>mentions_me</c> computed for the version that
    /// has just arrived. The mark is recomputed on every upsert (SPEC §6): the delta does not
    /// tell a new message from an edited one, so an edit that added a mention must not leave the
    /// row standing on the answer computed for its previous version. Recomputing is all that
    /// happens here — a toast and an agent run belong to an insert and not to an edit (SPEC §9),
    /// and both live in a later tranche.
    /// </summary>
    public async Task<CachedMessage> UpsertAsync(
        ServerMessage message,
        Room room,
        CancellationToken cancellationToken = default)
    {
        var row = CachedMessage.From(message) with
        {
            MentionsMe = await StateAsync(message, room, cancellationToken),
        };

        _messages.Upsert(row);
        return row;
    }

    /// <summary>
    /// The user's teams minus the ones SPEC §3 says do not concern him. Matched by name here and
    /// compared by id afterwards, so the blacklist stays readable while the decision stays on
    /// the identifier §12.21 requires.
    ///
    /// A name that matches none of his teams is reported once — not per message, or an hourly
    /// list would become a log line a minute. Silence would be the real cost of writing this by
    /// name: after a rename the entry does nothing and the mentions come back unexplained.
    /// </summary>
    private IReadOnlyList<TeamRef> Wanted(IReadOnlyList<TeamRef> mine)
    {
        if (_settings.IgnoredTeams.Count == 0)
        {
            return mine;
        }

        foreach (var name in _settings.IgnoredTeams)
        {
            if (!mine.Any(team => string.Equals(team.Name, name, StringComparison.OrdinalIgnoreCase))
                && _reported.Add(name))
            {
                _log.Write(
                    LogLevel.Warning,
                    $"ignore_teams names '{name}', which is none of your teams — "
                    + "a renamed team leaves the entry doing nothing (SPEC §3)");
            }
        }

        return mine
            .Where(team => !_settings.IgnoredTeams.Any(
                name => string.Equals(team.Name, name, StringComparison.OrdinalIgnoreCase)))
            .ToList();
    }

    /// <summary>
    /// SPEC §12.21: character by character over the whole length. A comparison by prefix, or one
    /// that truncates, takes a team's <c>roomId</c> for its <c>_id</c> — the two differ in the
    /// last character alone on the measured team — and stays green while being wrong.
    /// </summary>
    private static bool Same(string left, string right) => string.Equals(left, right, StringComparison.Ordinal);

    /// <summary>
    /// <c>u._id</c> — the author's id. Not <see cref="ServerMessage.Author"/>, which is the
    /// username: the id is what SPEC §9 compares, and comparing a username to an id is a
    /// check that can only ever answer "not mine".
    /// </summary>
    private static string? ReadAuthorId(JsonElement root) =>
        root.TryGetProperty("u", out var author) && author.ValueKind == JsonValueKind.Object
            ? ReadString(author, "_id")
            : null;

    /// <summary>
    /// <c>mentions[]</c> split into the grounds of SPEC §9. A human is told from a team by the
    /// absence of <c>type='team'</c> (SPEC §12.20), so the two lists cannot be one: the same id
    /// means different things on either side of that field. <c>@all</c> and <c>@here</c> are told
    /// from a human by the <c>_id</c> itself, and they are one answer rather than a list because
    /// nothing downstream cares which of the two words was used.
    /// </summary>
    private static (List<string> People, List<string> Teams, bool Everyone) ReadMentions(JsonElement root)
    {
        var people = new List<string>();
        var teams = new List<string>();
        var everyone = false;

        if (!root.TryGetProperty("mentions", out var mentions) || mentions.ValueKind != JsonValueKind.Array)
        {
            return (people, teams, everyone);
        }

        foreach (var entry in mentions.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object || ReadString(entry, "_id") is not { } id)
            {
                continue;
            }

            if (ReadString(entry, "type") is TeamType)
            {
                teams.Add(id);
            }
            else if (Same(id, AllId) || Same(id, HereId))
            {
                everyone = true;
            }
            else
            {
                people.Add(id);
            }
        }

        return (people, teams, everyone);
    }

    /// <summary>
    /// "My thread" is read off the root's <c>replies[]</c> — the list of participants — and never
    /// off the author of the root (SPEC §12.20). A root missing from the cache leaves the mark
    /// off: there is nowhere to learn the answer from (SPEC §9).
    /// </summary>
    private bool TakesPartInThread(ServerMessage message)
    {
        if (message.Tmid is null || _messages.Find(message.Tmid) is not { } root)
        {
            return false;
        }

        using var raw = JsonDocument.Parse(root.Raw);
        if (!raw.RootElement.TryGetProperty("replies", out var replies)
            || replies.ValueKind != JsonValueKind.Array)
        {
            return false;
        }

        return replies.EnumerateArray()
            .Where(reply => reply.ValueKind == JsonValueKind.String)
            .Any(reply => Same(reply.GetString()!, _userId));
    }

    private static string? ReadString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
}
