using RocketAgent.Core;

namespace RocketAgent.Reader;

/// <summary>
/// The tools that exist only when the server was started with
/// <see cref="McpStdioServer.DebugFlag"/> (SPEC §11.1).
///
/// The gate is not a formality. <c>set_room</c> decides how much history the collector
/// downloads, and §11 keeps it away from the agent's surface for one reason: an agent reads
/// message text that other people wrote, and text is not authority. What makes the exception
/// allowable is where the switch lives — on the command line, chosen by the human who wrote the
/// registration, and unreachable from anything the agent reads. A tool that turned the other
/// tools on would move that promise from the construction into the reviewer's attention.
///
/// Registered from here rather than written inline beside the eight read operations, so that
/// "which tools are gated" is a list one can read in one place.
/// </summary>
public static class DebugTools
{
    public const string SetRoom = "set_room";

    /// <summary>
    /// The descriptor, with the same argument names the watcher's own <c>set-room</c> takes —
    /// two spellings of one operation would be two places for the vocabulary of SPEC §4 to
    /// drift, which is why both go through <see cref="RoomMarkup"/>.
    /// </summary>
    public static IReadOnlyList<McpToolDescriptor> All { get; } =
    [
        new McpToolDescriptor
        {
            Name = SetRoom,
            Description = "Разметка комнаты: сколько истории качать (depth) и что делать с "
                + "новыми сообщениями (attention). Меняет поведение сборщика — доступно только "
                + "на debug-регистрации (SPEC §11.1).",
            Arguments =
            [
                new McpToolArgument
                {
                    Name = "room",
                    Description = "Имя комнаты или имя, показанное в клиенте (SPEC §4).",
                    Required = true,
                },
                new McpToolArgument
                {
                    Name = "depth",
                    Description = "unset, none, recent или full. Без него глубина не меняется.",
                    Required = false,
                },
                new McpToolArgument
                {
                    Name = "attention",
                    Description = "ignore, mentions или digest. Без него внимание не меняется.",
                    Required = false,
                },
            ],
        },
    ];
}
