namespace RocketAgent.Reader;

/// <summary>
/// One place <c>rocket-reader install</c> can register itself (SPEC §11.1): an application that
/// keeps its MCP servers in a JSON file, described by what differs between them and nothing
/// else. Everything the two hosts have in common — merge, round-trip, atomic write — lives in
/// <see cref="McpConfigFile"/> and is written once.
///
/// The path is composed by <see cref="McpHosts"/> out of a root that is handed in, the way SPEC
/// §2 has the data root decided once at start: nothing below reads <c>%APPDATA%</c>, or a test
/// would register the reader on the machine running it.
/// </summary>
public sealed record McpHost
{
    /// <summary>The application as a human names it, for the line the command prints.</summary>
    public required string Name { get; init; }

    /// <summary>The JSON file that holds the servers.</summary>
    public required string ConfigPath { get; init; }

    /// <summary>
    /// The folder whose existence means this application is installed for this user. For the two
    /// desktop hosts it is simply the folder the config file sits in, which is why this is
    /// optional and defaults to exactly that.
    ///
    /// The console client needs it said separately: its config is <c>~/.claude.json</c>, sitting
    /// in the home folder, and the home folder exists on every machine ever. Taking it as the
    /// marker would have <c>install</c> create a config file for an application nobody has —
    /// the same litter <see cref="McpConfigFile"/> refuses to leave for Claude Desktop.
    /// </summary>
    public string? PresenceFolder { get; init; }

    /// <summary>Where we look to answer «is this application here at all».</summary>
    public string InstalledMarker => PresenceFolder ?? Path.GetDirectoryName(ConfigPath)!;

    /// <summary>
    /// The key the map of servers sits under — <c>mcpServers</c> for Claude Desktop,
    /// <c>servers</c> for VS Code. Getting it wrong writes a key neither application reads, and
    /// nothing anywhere reports an error: the client simply shows no tools.
    /// </summary>
    public required string ServersKey { get; init; }

    /// <summary>
    /// The <c>type</c> of the entry, where the application takes one. VS Code names the
    /// transport (<c>"type": "stdio"</c>); Claude Desktop's entries are <c>command</c> and
    /// <c>args</c> alone, and a key it does not document is a guess we do not make in a file we
    /// did not write (SPEC §11.1).
    /// </summary>
    public string? TransportType { get; init; }
}
