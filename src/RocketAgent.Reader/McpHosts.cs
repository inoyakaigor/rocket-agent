namespace RocketAgent.Reader;

using RocketAgent.Core;

/// <summary>
/// Where the two MCP clients of SPEC §1 keep their server lists, on each of the three systems of
/// SPEC §2. The one place a path is composed, and the root is an argument — so a test can ask
/// for the macOS layout while running on Windows, and no test writes into the real
/// <c>%APPDATA%</c>.
///
/// This is not a fourth platform branch in the sense SPEC §2 closes the list against: the branch
/// is the same three roots §2 already has, reached one folder further along.
/// </summary>
public static class McpHosts
{
    public const string ClaudeDesktopName = "Claude Desktop";

    public const string VsCodeName = "VS Code";

    /// <summary>SPEC §11.1: <c>%APPDATA%\Claude\claude_desktop_config.json</c> and its macOS twin.</summary>
    public const string ClaudeDesktopFileName = "claude_desktop_config.json";

    /// <summary>SPEC §11.1: the user-level <c>mcp.json</c> of VS Code.</summary>
    public const string VsCodeFileName = "mcp.json";

    /// <summary>Claude Desktop's own folder under the user root.</summary>
    private const string ClaudeFolder = "Claude";

    /// <summary>VS Code's user profile folder, under which <c>mcp.json</c> lives.</summary>
    private static readonly string[] VsCodeFolder = ["Code", "User"];

    /// <summary>Where macOS keeps per-application data, unlike the other two.</summary>
    private static readonly string[] ApplicationSupport = ["Library", "Application Support"];

    /// <summary>
    /// The hosts worth trying on this system.
    /// </summary>
    /// <param name="userRoot">
    /// <c>%APPDATA%</c> on Windows, the home folder on macOS and Linux — the same meaning the
    /// watcher's autostart target gives it, so both self-installs compose their paths from one
    /// idea of "the user's own folder".
    /// </param>
    public static IReadOnlyList<McpHost> For(HostPlatform platform, string userRoot) =>
        platform switch
        {
            HostPlatform.Windows =>
            [
                ClaudeDesktop(Path.Combine(userRoot, ClaudeFolder)),
                VsCode(Path.Combine([userRoot, .. VsCodeFolder])),
            ],

            HostPlatform.MacOs =>
            [
                ClaudeDesktop(Path.Combine([userRoot, .. ApplicationSupport, ClaudeFolder])),
                VsCode(Path.Combine([userRoot, .. ApplicationSupport, .. VsCodeFolder])),
            ],

            // There is no Claude Desktop for Linux. A path invented for it would be a folder we
            // create for an application nobody has, and a line in the report claiming a
            // registration that can never be read (SPEC §11.1).
            HostPlatform.Linux => [VsCode(Path.Combine([userRoot, ".config", .. VsCodeFolder]))],

            _ => throw new ArgumentOutOfRangeException(
                nameof(platform),
                platform,
                "SPEC §2 knows Windows, macOS and Linux, and this is none of them"),
        };

    private static McpHost ClaudeDesktop(string folder) => new()
    {
        Name = ClaudeDesktopName,
        ConfigPath = Path.Combine(folder, ClaudeDesktopFileName),
        ServersKey = "mcpServers",
    };

    /// <summary>
    /// The user-level file and not a workspace <c>.vscode/mcp.json</c>: a binary registering
    /// itself has no workspace to pick, and writing into whichever folder the command happened to
    /// be run from would put the registration somewhere the user did not ask for and would not
    /// find again (SPEC §11.1).
    /// </summary>
    private static McpHost VsCode(string folder) => new()
    {
        Name = VsCodeName,
        ConfigPath = Path.Combine(folder, VsCodeFileName),
        ServersKey = "servers",
        TransportType = "stdio",
    };
}
