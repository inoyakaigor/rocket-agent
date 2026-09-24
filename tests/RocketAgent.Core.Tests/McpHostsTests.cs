using RocketAgent.Reader;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §11.1 — where <c>rocket-reader install</c> writes on each of the three systems. Nothing
/// here reads the real <c>%APPDATA%</c> or the real home folder: the root is handed in the way
/// <see cref="CachePaths"/> takes one (SPEC §2), so a test cannot register the reader on the
/// machine running it.
/// </summary>
public sealed class McpHostsTests
{
    private const string UserRoot = "/user-root";

    /// <summary>
    /// Deliberately not <see cref="UserRoot"/>: on Windows the two differ, and a test that used
    /// one string for both would pass while the console client's file was composed out of
    /// <c>%APPDATA%</c> (docs/bugs/25).
    /// </summary>
    private const string Home = "/home";

    /// <summary>SPEC §11.1: <c>%APPDATA%\Claude\claude_desktop_config.json</c>.</summary>
    [Fact]
    public void ClaudeDesktopOnWindowsSitsUnderTheAppDataClaudeFolder()
    {
        var host = Host(HostPlatform.Windows, McpHosts.ClaudeDesktopName);

        Assert.Equal(
            Path.Combine(UserRoot, "Claude", McpHosts.ClaudeDesktopFileName),
            host.ConfigPath);
    }

    /// <summary>
    /// SPEC §11.1: on macOS the same file lives under
    /// <c>~/Library/Application Support/Claude/</c>.
    /// </summary>
    [Fact]
    public void ClaudeDesktopOnMacOsSitsUnderLibraryApplicationSupport()
    {
        var host = Host(HostPlatform.MacOs, McpHosts.ClaudeDesktopName);

        Assert.Equal(
            Path.Combine(UserRoot, "Library", "Application Support", "Claude", McpHosts.ClaudeDesktopFileName),
            host.ConfigPath);
    }

    /// <summary>
    /// There is no Claude Desktop for Linux, so there is no place to register it — and inventing
    /// a path would be the guess SPEC §11.1 refuses to make.
    /// </summary>
    [Fact]
    public void LinuxHasNoClaudeDesktopToRegisterIn()
    {
        var names = McpHosts.For(HostPlatform.Linux, UserRoot, UserRoot).Select(host => host.Name);

        Assert.DoesNotContain(names, name => name == McpHosts.ClaudeDesktopName);
    }

    /// <summary>But VS Code is on all three (SPEC §11.1).</summary>
    [Theory]
    [InlineData(HostPlatform.Windows)]
    [InlineData(HostPlatform.MacOs)]
    [InlineData(HostPlatform.Linux)]
    public void VsCodeIsAHostOnEverySystem(HostPlatform platform)
    {
        var names = McpHosts.For(platform, UserRoot, UserRoot).Select(host => host.Name);

        Assert.Contains(names, name => name == McpHosts.VsCodeName);
    }

    /// <summary>
    /// SPEC §11.1: the user-level file, <c>Code/User/mcp.json</c>, and not a workspace
    /// <c>.vscode/mcp.json</c> — a self-install has no workspace to write into.
    /// </summary>
    [Fact]
    public void VsCodeOnWindowsIsTheUserLevelMcpJson()
    {
        var host = Host(HostPlatform.Windows, McpHosts.VsCodeName);

        Assert.Equal(
            Path.Combine(UserRoot, "Code", "User", McpHosts.VsCodeFileName),
            host.ConfigPath);
    }

    /// <summary>
    /// The two applications name the map of servers differently, and getting this wrong writes a
    /// key neither of them reads (SPEC §11.1).
    /// </summary>
    [Fact]
    public void ClaudeDesktopKeepsItsServersUnderMcpServers()
    {
        Assert.Equal("mcpServers", Host(HostPlatform.Windows, McpHosts.ClaudeDesktopName).ServersKey);
    }

    /// <inheritdoc cref="ClaudeDesktopKeepsItsServersUnderMcpServers"/>
    [Fact]
    public void VsCodeKeepsItsServersUnderServers()
    {
        Assert.Equal("servers", Host(HostPlatform.Windows, McpHosts.VsCodeName).ServersKey);
    }

    /// <summary>
    /// VS Code names the transport in the entry; Claude Desktop's entry is <c>command</c> and
    /// <c>args</c> alone, and a <c>type</c> key there would be a guess (SPEC §11.1).
    /// </summary>
    [Fact]
    public void VsCodeEntryNamesTheStdioTransport()
    {
        Assert.Equal("stdio", Host(HostPlatform.Windows, McpHosts.VsCodeName).TransportType);
    }

    /// <inheritdoc cref="VsCodeEntryNamesTheStdioTransport"/>
    [Fact]
    public void ClaudeDesktopEntryNamesNoTransport()
    {
        Assert.Null(Host(HostPlatform.Windows, McpHosts.ClaudeDesktopName).TransportType);
    }

    /// <summary>
    /// A fourth system is a refusal and not a default, exactly as SPEC §2 keeps the list of three
    /// closed.
    /// </summary>
    [Fact]
    public void AnUnknownSystemIsRefused() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => McpHosts.For((HostPlatform)99, UserRoot, UserRoot));

    /// <summary>
    /// docs/bugs/25 — the console client is the third host, and it is on all three systems: its
    /// file is composed out of the home folder, which every system has under that name.
    ///
    /// This is the client the user's work sessions actually are. Registering in the two desktop
    /// applications and not here is how the whole point of docs/bugs/19 was missed: the skills
    /// were laid out where those sessions could see them, and the tools they name were not
    /// registered in them.
    /// </summary>
    [Theory]
    [InlineData(HostPlatform.Windows)]
    [InlineData(HostPlatform.MacOs)]
    [InlineData(HostPlatform.Linux)]
    public void ClaudeCodeIsAHostOnEverySystem(HostPlatform platform)
    {
        var host = Separate(platform, McpHosts.ClaudeCodeName);

        Assert.Equal(Path.Combine(Home, McpHosts.ClaudeCodeFileName), host.ConfigPath);
    }

    /// <summary>
    /// And it is composed out of the home folder even on Windows, where that is not the root the
    /// other two hosts use. The file is <c>~/.claude.json</c>, never
    /// <c>%APPDATA%\.claude.json</c>.
    /// </summary>
    [Fact]
    public void ClaudeCodeOnWindowsTakesTheHomeFolderAndNotAppData()
    {
        var host = Separate(HostPlatform.Windows, McpHosts.ClaudeCodeName);

        Assert.StartsWith(Home, host.ConfigPath, StringComparison.Ordinal);
        Assert.DoesNotContain(UserRoot, host.ConfigPath, StringComparison.Ordinal);
    }

    /// <summary>
    /// The top-level <c>mcpServers</c>, which is the client's <c>user</c> scope: one
    /// registration for the machine. The same file also holds a per-folder map under
    /// <c>projects</c>, and writing there would register the reader for whichever checkout
    /// happened to be open — the exact shape of the defect this fixes.
    /// </summary>
    [Fact]
    public void ClaudeCodeKeepsItsServersUnderTheTopLevelMcpServers()
    {
        Assert.Equal("mcpServers", Separate(HostPlatform.Windows, McpHosts.ClaudeCodeName).ServersKey);
    }

    /// <summary>
    /// Whether the client is installed is answered by its <c>~/.claude</c> folder and not by the
    /// folder its config sits in — that one is the home folder, which exists on every machine
    /// ever, so taking it would have <c>install</c> write a config for an application nobody has.
    /// </summary>
    [Fact]
    public void ClaudeCodeIsKnownByItsOwnFolderAndNotByTheHomeFolder()
    {
        var host = Separate(HostPlatform.Windows, McpHosts.ClaudeCodeName);

        Assert.Equal(Path.Combine(Home, McpHosts.ClaudeCodeFolder), host.InstalledMarker);
        Assert.NotEqual(Path.GetDirectoryName(host.ConfigPath), host.InstalledMarker);
    }

    /// <summary>
    /// The two desktop hosts say nothing about presence, and mean the folder their file is in.
    /// </summary>
    [Fact]
    public void ADesktopHostIsKnownByTheFolderItsConfigSitsIn()
    {
        var host = Host(HostPlatform.Windows, McpHosts.ClaudeDesktopName);

        Assert.Equal(Path.GetDirectoryName(host.ConfigPath), host.InstalledMarker);
    }

    private static McpHost Host(HostPlatform platform, string name) =>
        McpHosts.For(platform, UserRoot, UserRoot).Single(host => host.Name == name);

    /// <summary>The two roots told apart, for the host that is composed out of the second one.</summary>
    private static McpHost Separate(HostPlatform platform, string name) =>
        McpHosts.For(platform, UserRoot, Home).Single(host => host.Name == name);
}
