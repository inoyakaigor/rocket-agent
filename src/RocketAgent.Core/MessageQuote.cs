using System.Text;
using System.Text.Json;

namespace RocketAgent.Core;

/// <summary>
/// What a message quotes, out of <see cref="CachedMessage.Raw"/> (docs/bugs/24).
///
/// A forwarded message carries no text of its own: Rocket.Chat writes the body as a bare
/// markdown link, <c>[ ](…?msg=…)</c>, and puts the quoted author, moment and text into
/// <c>attachments[]</c>. Every read operation showed the body and nothing else, so a forward
/// arrived as an empty line. Measured on the live cache: 171 messages whose whole text is such
/// a link, and 69 of them carry real text in the attachment — «@all Всем привет 👋 Хорошие
/// новости по подпискам Claude…» among them.
///
/// The chain is followed to its end, and that costs nothing: Rocket.Chat nests the whole thing
/// inside the same field, <c>attachments[].attachments[]</c>, so a forward of a forward of a
/// forward arrives in one row and no request is needed for any of it. Measured on the live
/// cache — 150 chains one deep, 16 two deep, 3 three deep — and 160 of those 169 end in real
/// text. The official client shows the same nesting, and what a person came to read sits at the
/// bottom of it.
/// </summary>
public static class MessageQuote
{
    /// <summary>The field Rocket.Chat puts a quote under, at every level of the nesting.</summary>
    private const string Field = "attachments";

    /// <summary>
    /// How far down the chain is followed. The deepest measured on the live cache is three; the
    /// bound exists only so that a payload nested beyond reason cannot turn one message into a
    /// whole answer.
    /// </summary>
    public const int MaxDepth = 10;

    /// <summary>Marks one step down the chain, the way a quote of a quote is written anywhere.</summary>
    private const string Deeper = "> ";

    /// <summary>
    /// The quotes of one message, one per line as <c>author, moment: text</c>, or <c>null</c>
    /// when the message quotes nothing — which is almost every message.
    /// </summary>
    public static string? Of(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        using var document = JsonDocument.Parse(raw);

        if (!document.RootElement.TryGetProperty(Field, out var attachments)
            || attachments.ValueKind is not JsonValueKind.Array)
        {
            return null;
        }

        var quoted = new StringBuilder();
        Walk(attachments, depth: 0, quoted);

        return quoted.Length > 0 ? quoted.ToString() : null;
    }

    /// <summary>
    /// One layer of quotes and everything nested under it. Each line opens with as many marks as
    /// the depth it came from, so a reader sees who quoted whom instead of a flat pile — and the
    /// deepest line, which is usually the one worth reading, is the one that stands out.
    /// </summary>
    private static void Walk(JsonElement attachments, int depth, StringBuilder quoted)
    {
        if (depth >= MaxDepth)
        {
            return;
        }

        foreach (var attachment in attachments.EnumerateArray())
        {
            // A quote is an attachment that names the message it came from. An uploaded file is
            // an attachment too (SPEC §8) and has no message_link — it belongs to get_file, not
            // here.
            if (Read(attachment, "message_link") is null)
            {
                continue;
            }

            // A link with nothing under it is skipped rather than printed empty: the step it
            // stands for is visible in the depth of the line below it.
            if (Read(attachment, "text") is { } text && text.Trim().Length > 0)
            {
                if (quoted.Length > 0)
                {
                    quoted.Append('\n');
                }

                var author = Read(attachment, "author_name") ?? "—";
                var moment = Read(attachment, "ts") is { } stamp
                    ? RocketTime.ToIso(RocketTime.ParseIso(stamp))
                    : "—";

                // The prefix goes on every line of the quoted text, not just the first: a
                // forwarded message is often several lines, and a continuation without the mark
                // reads as the forwarder's own words.
                var mark = string.Concat(Enumerable.Repeat(Deeper, depth + 1));
                var head = $"{mark}{author}, {moment}: ";

                foreach (var line in text.ReplaceLineEndings("\n").Split('\n'))
                {
                    quoted.Append(head.Length > 0 ? head : mark).Append(line).Append('\n');
                    head = string.Empty;
                }

                // The newline after the last line belongs to the next entry, which writes its
                // own above.
                quoted.Length--;
            }

            if (attachment.TryGetProperty(Field, out var nested)
                && nested.ValueKind is JsonValueKind.Array)
            {
                Walk(nested, depth + 1, quoted);
            }
        }
    }

    private static string? Read(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
}
