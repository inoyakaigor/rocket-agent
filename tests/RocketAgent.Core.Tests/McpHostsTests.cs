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
        var names = McpHosts.For(HostPlatform.Linux, UserRoot).Select(host => host.Name);

        Assert.DoesNotContain(names, name => name == McpHosts.ClaudeDesktopName);
    }

    /// <summary>But VS Code is on all three (SPEC §11.1).</summary>
    [Theory]
    [InlineData(HostPlatform.Windows)]
    [InlineData(HostPlatform.MacOs)]
    [InlineData(HostPlatform.Linux)]
    public void VsCodeIsAHostOnEverySystem(HostPlatform platform)
    {
        var names = McpHosts.For(platform, UserRoot).Select(host => host.Name);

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
        Assert.Throws<ArgumentOutOfRangeException>(() => McpHosts.For((HostPlatform)99, UserRoot));

    private static McpHost Host(HostPlatform platform, string name) =>
        McpHosts.For(platform, UserRoot).Single(host => host.Name == name);
}
