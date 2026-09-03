using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace RocketAgent.Reader;

/// <summary>
/// How somebody else's JSON file is laid out on disk — indentation, line ending, trailing
/// newline. SPEC §11.1 has <c>install</c> add one key to a file the user owns and give the rest
/// back untouched; the tree survives that on its own, the whitespace does not.
///
/// Without this the command reindents every line of a file it came to add three lines to. The
/// user then opens a diff, sees his whole configuration rewritten, and has no way to tell what
/// we actually changed — which is the same trust problem as losing his other servers, only
/// quieter.
/// </summary>
public sealed record JsonLayout
{
    /// <summary>
    /// What a file we create ourselves gets: two spaces, LF, and a newline at the end. It is
    /// what both applications write when they write the file themselves, so the first thing the
    /// user sees in his own config does not look foreign.
    /// </summary>
    public static readonly JsonLayout Default = new()
    {
        IndentCharacter = ' ',
        IndentSize = 2,
        NewLine = "\n",
        TrailingNewLine = true,
    };

    /// <summary>The widest indent <see cref="JsonSerializerOptions.IndentSize"/> accepts.</summary>
    private const int WidestIndent = 127;

    public required char IndentCharacter { get; init; }

    public required int IndentSize { get; init; }

    public required string NewLine { get; init; }

    /// <summary>Whether the file ends with a line break, as most editors leave it.</summary>
    public required bool TrailingNewLine { get; init; }

    /// <summary>
    /// The layout of a file that is already there. Read off the text rather than configured:
    /// VS Code writes its <c>mcp.json</c> with the editor's own tab settings and CRLF on
    /// Windows, Claude Desktop writes two spaces and LF, and neither is ours to normalise.
    /// </summary>
    public static JsonLayout Detect(string text)
    {
        var indent = FirstIndent(text);

        return new JsonLayout
        {
            IndentCharacter = indent.Length > 0 && indent[0] == '\t' ? '\t' : ' ',
            IndentSize = indent.Length is > 0 and <= WidestIndent ? indent.Length : Default.IndentSize,

            // A single CRLF anywhere decides it: a file mixing the two is already inconsistent,
            // and the majority style is not worth counting for.
            NewLine = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n",
            TrailingNewLine = text.EndsWith('\n'),
        };
    }

    /// <summary>The tree written back out in this layout.</summary>
    public string Render(JsonNode node)
    {
        var text = node.ToJsonString(
            new JsonSerializerOptions
            {
                WriteIndented = true,
                IndentCharacter = IndentCharacter,
                IndentSize = IndentSize,

                // Stated rather than left alone: the writer's own default is the line ending of
                // the machine it runs on, so a config written on Windows would come back with
                // every line changed the first time the same file is touched from a Mac.
                NewLine = NewLine,

                // Nothing here is ever put into a web page, and the default encoder escapes
                // Cyrillic, `&` and `+` on sight. A path with a Russian folder in it, or somebody
                // else's server argument holding an ampersand, would come back as \uXXXX escapes
                // — lines rewritten in a file we did not come to change.
                Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            });

        return TrailingNewLine ? text + NewLine : text;
    }

    /// <summary>
    /// The indentation of the first line that has any — one nesting level, because JSON written
    /// by a formatter indents the first child of the root by exactly one step.
    /// </summary>
    private static string FirstIndent(string text)
    {
        foreach (var line in text.Split('\n'))
        {
            var width = 0;

            while (width < line.Length && (line[width] == ' ' || line[width] == '\t'))
            {
                width++;
            }

            // A line that is nothing but whitespace says nothing about the indent step.
            if (width > 0 && width < line.Length && line[width] != '\r')
            {
                return line[..width];
            }
        }

        return string.Empty;
    }
}
