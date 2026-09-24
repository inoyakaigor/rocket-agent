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

    /// <summary>
    /// The console client, named the way its own documentation names it — and not «Claude
    /// Desktop's terminal», because the person reading the report has to tell the two apart.
    /// </summary>
    public const string ClaudeCodeName = "Claude Code";

    /// <summary>SPEC §11.1: <c>%APPDATA%\Claude\claude_desktop_config.json</c> and its macOS twin.</summary>
    public const string ClaudeDesktopFileName = "claude_desktop_config.json";

    /// <summary>SPEC §11.1: the user-level <c>mcp.json</c> of VS Code.</summary>
    public const string VsCodeFileName = "mcp.json";

    /// <summary>
    /// The console client's own file, <c>~/.claude.json</c> — one name on all three systems,
    /// because it is composed from the home folder and not from a per-system application root.
    /// </summary>
    public const string ClaudeCodeFileName = ".claude.json";

    /// <summary>
    /// The folder the console client keeps everything else in — sessions, projects, the user's
    /// skills. Its existence is what tells us the client is installed here, since the file
    /// beside it lives in a home folder every machine has.
    /// </summary>
    public const string ClaudeCodeFolder = ".claude";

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
    /// <param name="home">
    /// The home folder itself, which on Windows is not <paramref name="userRoot"/>. Taken as a
    /// second argument rather than derived: <c>%APPDATA%</c> can be redirected, so climbing two
    /// folders up from it to find the home folder would be a guess, and the caller already
    /// knows both answers. On macOS and Linux the two are the same string.
    /// </param>
    public static IReadOnlyList<McpHost> For(HostPlatform platform, string userRoot, string home) =>
        platform switch
        {
            HostPlatform.Windows =>
            [
                ClaudeDesktop(Path.Combine(userRoot, ClaudeFolder)),
                VsCode(Path.Combine([userRoot, .. VsCodeFolder])),
                ClaudeCode(home),
            ],

            HostPlatform.MacOs =>
            [
                ClaudeDesktop(Path.Combine([userRoot, .. ApplicationSupport, ClaudeFolder])),
                VsCode(Path.Combine([userRoot, .. ApplicationSupport, .. VsCodeFolder])),
                ClaudeCode(home),
            ],

            // There is no Claude Desktop for Linux. A path invented for it would be a folder we
            // create for an application nobody has, and a line in the report claiming a
            // registration that can never be read (SPEC §11.1).
            HostPlatform.Linux =>
            [
                VsCode(Path.Combine([userRoot, ".config", .. VsCodeFolder])),
                ClaudeCode(home),
            ],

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

    /// <summary>
    /// The console client (docs/bugs/25). Its <c>mcpServers</c> sits at the top level of
    /// <c>~/.claude.json</c>, which is the client's <c>user</c> scope: one registration for the
    /// machine, not tied to the folder the command happened to be run from.
    ///
    /// That is the same argument by which VS Code gets the user-level <c>mcp.json</c> — and here
    /// it decides more, because the same file also holds a <c>projects</c> object with a
    /// per-folder <c>mcpServers</c> in it. Writing there would register the reader for whichever
    /// checkout was open at install time and nowhere else, which is exactly the shape of the
    /// defect: the sessions that needed Rocket.Chat were open in the user's work folders, not in
    /// this project's.
    ///
    /// Measured on 24 September: the file is 76 KB of the client's own state — 63 keys beside
    /// <c>mcpServers</c>, and a <c>projects</c> object holding 38 folders. That is why the write
    /// goes through <see cref="McpConfigFile"/> unchanged: round-trip the tree, merge one key,
    /// stage and move. Rebuilding this file from what we think is in it would cost the person
    /// their client's history.
    /// </summary>
    private static McpHost ClaudeCode(string home) => new()
    {
        Name = ClaudeCodeName,
        ConfigPath = Path.Combine(home, ClaudeCodeFileName),
        ServersKey = "mcpServers",
        // Measured from an entry the client wrote itself: "type": "stdio", then command and
        // args. Claude Desktop is the odd one out in taking no type, not this.
        TransportType = "stdio",
        PresenceFolder = Path.Combine(home, ClaudeCodeFolder),
    };
}
