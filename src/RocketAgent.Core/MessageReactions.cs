using System.Text.Json;

namespace RocketAgent.Core;

/// <summary>
/// The reactions of one message as the transcript shows them (SPEC §11, docs/bugs/20):
/// <c>✅ o.popov, 👍 j.gordienko</c> — the symbol and the people who set it.
///
/// Read out of <see cref="CachedMessage.Raw"/> and given no column of its own, the same way
/// <c>mentions[]</c> is (SPEC §4): the server response already holds the answer verbatim, and
/// a reaction moves <c>_updatedAt</c>, so the UPDATED chain rewrites <c>raw</c> and the field
/// stays fresh by itself.
///
/// The names are part of it and not an extra. The question that made this a bug was «стоит ли
/// ✅ на моих сообщениях» — asked in order to find out whether <b>the reviewer</b> had marked
/// them, which a count cannot answer.
/// </summary>
public static class MessageReactions
{
    /// <summary>
    /// The widest one emoji and its people may be before the names give way to a count.
    ///
    /// Measured over the 8255 cached messages that carry reactions: the median renders in 14
    /// characters and the 99th percentile in 138, but one company-wide poll holds 255 usernames
    /// on a single emoji and renders in 3014. At this bound 8096 messages keep every name, 144
    /// lose the names of one emoji to a count, and 15 lose a whole emoji off the end.
    /// </summary>
    public const int GroupMaxChars = 64;

    /// <summary>The widest the whole list may be; see <see cref="GroupMaxChars"/> for the measurement.</summary>
    public const int SegmentMaxChars = 200;

    /// <summary>The field of the server response, as Rocket.Chat spells it.</summary>
    private const string Field = "reactions";

    /// <summary>
    /// The rendered list, or <c>null</c> when the message has no reactions — which is the common
    /// case and the one that must cost nothing.
    /// </summary>
    public static string? Of(string raw)
    {
        // A row built without a server response behind it — the one resolve_message makes out of
        // a quote (SPEC §7) — has nothing to read, and asking the parser about it would turn a
        // message we do have into an error.
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        using var document = JsonDocument.Parse(raw);

        if (!document.RootElement.TryGetProperty(Field, out var reactions)
            || reactions.ValueKind is not JsonValueKind.Object)
        {
            return null;
        }

        // Most used first, so that what falls off the end below is the least told. Ordering is
        // stable, so two emoji with the same count stay in the order the server listed them —
        // which is the order they were first set in.
        var groups = reactions.EnumerateObject()
            .Select(reaction => (reaction.Name, Users: Users(reaction.Value)))
            .OrderByDescending(group => group.Users.Count)
            .Select(group => Group(group.Name, group.Users))
            .ToList();

        if (groups.Count == 0)
        {
            return null;
        }

        // Whole emoji off the end and the number of them said outright — the rule the rest of
        // §11 already follows for a table and for a transcript.
        var dropped = 0;
        while (Segment(groups, dropped).Length > SegmentMaxChars && groups.Count > 1)
        {
            groups.RemoveAt(groups.Count - 1);
            dropped++;
        }

        return Segment(groups, dropped);
    }

    /// <summary>One emoji with its people, or with their number when they do not fit.</summary>
    private static string Group(string shortcode, IReadOnlyList<string> users)
    {
        var symbol = EmojiNames.Symbol(shortcode);
        var named = users.Count == 0 ? symbol : $"{symbol} {string.Join(' ', users)}";

        return named.Length <= GroupMaxChars ? named : $"{symbol} ×{users.Count}";
    }

    private static string Segment(IEnumerable<string> groups, int dropped)
    {
        var line = string.Join(", ", groups);

        return dropped == 0 ? line : $"{line} +{dropped}";
    }

    /// <summary>
    /// The <c>usernames</c> of one reaction. Rocket.Chat also sends a parallel <c>names</c> of
    /// display names; the username is what every other line of a transcript signs with, and two
    /// spellings of the same person on one line would read as two people.
    /// </summary>
    private static IReadOnlyList<string> Users(JsonElement reaction) =>
        reaction.TryGetProperty("usernames", out var usernames)
            && usernames.ValueKind is JsonValueKind.Array
                ? usernames.EnumerateArray()
                    .Select(user => user.GetString())
                    .OfType<string>()
                    .ToList()
                : [];
}
