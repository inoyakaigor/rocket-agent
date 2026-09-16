using System.Reflection;

namespace RocketAgent.Core;

/// <summary>
/// The shortcode a reaction is stored under turned into the symbol a person wrote in the
/// request — <c>:white_check_mark:</c> into ✅ (docs/bugs/20).
///
/// The table travels inside the binary because no server will give it to us. Measured on the
/// SDK and on the REST surface: a reaction is
/// <c>{ ":thumbsup:": { "usernames": [...] } }</c> and nothing more, and the only emoji
/// endpoints are <c>emoji-custom.*</c>, which are about a workspace's uploaded images. The
/// name-to-symbol set lives in the Rocket.Chat frontend (emoji-toolkit), so a client that
/// wants to print ✅ has to carry it.
///
/// Unlike the toast pictures it is never written to disk (<see cref="IconAsset"/> does that
/// because an external notification tool needs a path): this table is read by our own process,
/// so the resource stream is parsed once into a dictionary and that is the whole life of it.
/// </summary>
public static class EmojiNames
{
    /// <summary>
    /// The resource as <c>RocketAgent.Core.csproj</c> names it, spelled out there for the same
    /// reason as the pictures: the SDK's default name follows the folder, so moving
    /// <c>assets\</c> would rename it and break the lookup at run time.
    /// </summary>
    public const string ResourceName = "RocketAgent.Core.assets.emoji.tsv";

    /// <summary>
    /// Read on the first reaction rendered and not before: a transcript of a room where nobody
    /// reacted should not pay for 6548 lines.
    /// </summary>
    private static readonly Lazy<Dictionary<string, string>> Table = new(Load);

    /// <summary>
    /// The symbol for a shortcode, with or without its colons.
    ///
    /// An unknown name comes back <b>as it was given</b>, colons and all, and is never marked as
    /// a custom emoji. It cannot be: measured on the live cache, 18 of 9253 uses miss the table,
    /// and one of the five names behind them is <c>:iphone:</c> — a plain 📱 that emoji-toolkit 9
    /// renamed to <c>:mobile_phone:</c>. A workspace's own image and a set version we have
    /// drifted from look exactly alike from here.
    /// </summary>
    public static string Symbol(string shortcode) =>
        Table.Value.TryGetValue(shortcode.Trim(':'), out var symbol) ? symbol : shortcode;

    /// <summary>
    /// The embedded table: <c>name&lt;TAB&gt;symbol</c>, <c>#</c> for the provenance lines.
    /// </summary>
    /// <exception cref="CacheUnavailableException">
    /// Not in this build — a mistake in the project file, and one that has to read as one.
    /// </exception>
    private static Dictionary<string, string> Load()
    {
        using var resource = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName)
            ?? throw new CacheUnavailableException(
                $"the emoji table '{ResourceName}' is not embedded in this build of "
                + $"{typeof(EmojiNames).Assembly.GetName().Name}, so no reaction can be named");

        using var reader = new StreamReader(resource);
        var table = new Dictionary<string, string>(StringComparer.Ordinal);

        while (reader.ReadLine() is { } line)
        {
            if (line.Length == 0 || line[0] == '#')
            {
                continue;
            }

            var tab = line.IndexOf('\t');

            // Add and not TryAdd: measured on the shipped file, all 6548 names are distinct —
            // a name in there twice means the generator broke, and a broken table should say so
            // rather than quietly answer with whichever line came first.
            table.Add(line[..tab], line[(tab + 1)..]);
        }

        return table;
    }
}
