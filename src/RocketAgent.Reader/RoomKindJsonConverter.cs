using System.Text.Json;
using System.Text.Json.Serialization;
using RocketAgent.Core;

namespace RocketAgent.Reader;

/// <summary>
/// Writes <see cref="RoomKind"/> as the raw <c>t</c> of <c>rooms.get</c> — the letter SPEC §4
/// stores and the CLI's own room table shows, so both surfaces name a discussion the same way.
///
/// Through <see cref="RoomKinds"/> and never through a spelling of its own: three letters
/// written out twice are three letters that can drift, and the copy an agent reads back would be
/// the one nobody kept in step. The other enumerations of an answer need no converter of their
/// own — the naming policy of <see cref="McpJson"/> already spells them the way their columns do.
/// </summary>
public sealed class RoomKindJsonConverter : JsonConverter<RoomKind>
{
    public override RoomKind Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
    {
        var word = reader.GetString();

        return RoomKinds.TryParse(word ?? string.Empty, out var kind)
            ? kind
            : throw new JsonException($"'{word}' is not a room kind");
    }

    public override void Write(Utf8JsonWriter writer, RoomKind value, JsonSerializerOptions options) =>
        writer.WriteStringValue(RoomKinds.ToRaw(value));
}
