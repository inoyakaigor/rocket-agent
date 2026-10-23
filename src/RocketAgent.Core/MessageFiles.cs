using System.Text;
using System.Text.Json;

namespace RocketAgent.Core;

/// <summary>
/// The attachments of one message, as the transcript and the MCP answer show them (SPEC §11,
/// docs/bugs/37): <c>6adb55cc38d8760ddcd0b538 Screen Recording.mov (58 МБ)</c> — the identifier
/// first, because that is what <c>get_file</c> is called with.
///
/// Read out of <see cref="CachedMessage.Raw"/> and given no column of its own, the same way
/// reactions and the quote are (SPEC §4): the server response already holds the answer, and the
/// UPDATED chain keeps <c>raw</c> fresh by itself.
///
/// The identifier is the whole point. <c>get_file</c> has always worked, and was unusable:
/// nothing in a message told the caller what to put in it. Measured 23 October — an agent asked
/// for a screencast, had only the message id to offer, and got «attachment … is not registered
/// in the cache» about a file that was cached and already downloaded.
/// </summary>
public static class MessageFiles
{
    /// <summary>The widest the whole list may be before it gives way to a count.</summary>
    public const int SegmentMaxChars = 200;

    /// <summary>The field of the server response that carries the attachments, as Rocket.Chat spells it.</summary>
    private const string Field = "files";

    /// <summary>
    /// The rendered list, or <c>null</c> when the message carries nothing — the common case,
    /// which must cost nothing.
    /// </summary>
    public static string? Of(string raw)
    {
        if (string.IsNullOrEmpty(raw))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(raw);

            if (!document.RootElement.TryGetProperty(Field, out var files)
                || files.ValueKind != JsonValueKind.Array
                || files.GetArrayLength() == 0)
            {
                return null;
            }

            var rendered = new StringBuilder();
            var shown = 0;

            foreach (var file in files.EnumerateArray())
            {
                var line = One(file);

                if (line is null)
                {
                    continue;
                }

                // Cut by whole attachments and say how many are left: half an identifier is
                // worse than none, because it is pasted into get_file and refused.
                if (rendered.Length > 0 && rendered.Length + line.Length + 2 > SegmentMaxChars)
                {
                    rendered.Append(CultureFree($", ещё {files.GetArrayLength() - shown}"));
                    break;
                }

                if (rendered.Length > 0)
                {
                    rendered.Append(", ");
                }

                rendered.Append(line);
                shown++;
            }

            return rendered.Length > 0 ? rendered.ToString() : null;
        }
        catch (JsonException)
        {
            // raw is what the server sent and nothing here repairs it: a message whose json we
            // cannot read still has its text, and that is what the reader came for.
            return null;
        }
    }

    /// <summary>
    /// One attachment: identifier, name, and the size when the server gave one. The size is
    /// there so a person can tell a screenshot from a sixty-megabyte screencast before asking
    /// for it.
    /// </summary>
    private static string? One(JsonElement file)
    {
        if (file.ValueKind != JsonValueKind.Object
            || !file.TryGetProperty("_id", out var id)
            || id.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        var name = file.TryGetProperty("name", out var named) && named.ValueKind == JsonValueKind.String
            ? named.GetString()
            : null;

        var size = file.TryGetProperty("size", out var bytes) && bytes.ValueKind == JsonValueKind.Number
            ? Megabytes(bytes.GetInt64())
            : null;

        return (name, size) switch
        {
            (null, _) => id.GetString(),
            (_, null) => $"{id.GetString()} {name}",
            _ => $"{id.GetString()} {name} ({size})",
        };
    }

    /// <summary>
    /// A size a person reads, not a byte count. Rounded to whole units below a megabyte because
    /// the difference between 12 and 13 KB is not a difference anybody acts on.
    /// </summary>
    private static string Megabytes(long bytes) =>
        bytes >= 1024 * 1024
            ? CultureFree($"{bytes / 1024d / 1024d:0.#} МБ")
            : CultureFree($"{Math.Max(1, bytes / 1024)} КБ");

    private static string CultureFree(FormattableString text) =>
        FormattableString.Invariant(text);
}
