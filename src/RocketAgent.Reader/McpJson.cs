using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using RocketAgent.Core;

namespace RocketAgent.Reader;

/// <summary>
/// How an answer of the MCP surface becomes JSON (SPEC §11). One set of options and one place
/// that measures it, because <c>output_max_chars</c> is a ceiling on the answer the caller
/// receives: measured against anything but the very text the transport writes, it is a guess
/// about somebody else's serialiser — which is how a day of one room went out at more than
/// three times the ceiling while the surface reported nothing cut.
/// </summary>
public static class McpJson
{
    public static JsonSerializerOptions Options { get; } = new()
    {
        // SPEC §4, §11: an enumeration goes out as the word its column stores, so the value the
        // agent read in one answer is the value it can filter the next one by — `depth` read
        // back as 2 and passed back as 2 is refused, and the round trip §11 promises is broken.
        // The policy spells what the columns spell (`recent`, `waiting_user`, `cache`); the one
        // enumeration whose word is a letter rather than its own name goes first, because a
        // factory earlier in the list would answer for it.
        Converters =
        {
            new RoomKindJsonConverter(),
            new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower),
        },

        // A field the operation does not answer with is left out rather than sent empty: nine of
        // them rode on every answer, and on a `get_file` answer they were more of it than the
        // path it was called for. A field the operation does answer with is sent even when it
        // holds nothing — see McpToolResult, where absent and empty are two different facts.
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,

        // The default encoder escapes Cyrillic on sight, and the message text here is Russian:
        // the answer would arrive as \uXXXX at six characters a letter, both in what the agent
        // reads and in what the ceiling below measures.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,

        TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { RawStaysInTheCache } },
    };

    /// <summary>The answer as the transport hands it to the client.</summary>
    public static JsonElement Element(McpToolResult result) =>
        JsonSerializer.SerializeToElement(result, Options);

    /// <summary>
    /// How many characters that answer costs the caller — what <c>output_max_chars</c> is the
    /// ceiling on (SPEC §11).
    /// </summary>
    public static int Length(McpToolResult result) =>
        JsonSerializer.Serialize(result, Options).Length;

    /// <summary>
    /// <see cref="CachedMessage.Raw"/> stays in the cache and does not travel. SPEC §4 keeps the
    /// verbatim server response on the row because <c>mentions[]</c> and <c>replies[]</c> have no
    /// column of their own, but that is ours to read: none of the eight operations of §11 needs
    /// it, and <c>mentions_me</c> is already a column of its own. Measured live: one day of one
    /// room spent 42712 of the 67779 characters of the answer on this field, eleven times the
    /// message text it was shipped beside.
    ///
    /// Dropped here rather than by an attribute on the row, because a <c>required</c> property
    /// the serialiser is told to ignore can no longer be read back at all — and here is the one
    /// place an answer is written, so nothing else can ship it by accident.
    /// </summary>
    private static void RawStaysInTheCache(JsonTypeInfo type)
    {
        if (type.Type != typeof(CachedMessage))
        {
            return;
        }

        foreach (var property in type.Properties)
        {
            if (property.Name == nameof(CachedMessage.Raw))
            {
                property.ShouldSerialize = static (_, _) => false;
            }
        }
    }
}
