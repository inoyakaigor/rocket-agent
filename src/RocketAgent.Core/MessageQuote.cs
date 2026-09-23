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
/// One level deep and no further. A quote of a quote exists (4 of those 171), and following it
/// would mean fetching messages that may not be cached at all — a read that goes to the server
/// behind the caller's back is what SPEC §6 refuses.
/// </summary>
public static class MessageQuote
{
    /// <summary>The field Rocket.Chat puts a quote under.</summary>
    private const string Field = "attachments";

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

        foreach (var attachment in attachments.EnumerateArray())
        {
            // A quote is an attachment that names the message it came from. An uploaded file is
            // an attachment too (SPEC §8) and has no message_link — it belongs to get_file, not
            // here.
            if (Read(attachment, "message_link") is null
                || Read(attachment, "text") is not { } text
                || text.Trim().Length == 0)
            {
                continue;
            }

            if (quoted.Length > 0)
            {
                quoted.Append('\n');
            }

            var author = Read(attachment, "author_name") ?? "—";
            var moment = Read(attachment, "ts") is { } stamp
                ? RocketTime.ToIso(RocketTime.ParseIso(stamp))
                : "—";

            quoted.Append(author).Append(", ").Append(moment).Append(": ").Append(text);
        }

        return quoted.Length > 0 ? quoted.ToString() : null;
    }

    private static string? Read(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
}
