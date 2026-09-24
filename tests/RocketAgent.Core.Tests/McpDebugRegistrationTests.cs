using System.Text.Json.Nodes;
using RocketAgent.Core.Tests.Fakes;
using RocketAgent.Reader;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §11.1 — two registrations of the same reader, side by side.
///
/// The point is an operational one. A release build sits in the client the human actually uses,
/// while a development build gets rebuilt in the middle of a session; if both registrations
/// named the same server and the same file, every rebuild would break the working one under his
/// hands. So <c>install --debug</c> writes a second entry under a name of its own, and the two
/// coexist.
///
/// Which binary gets registered is settled by which binary was run, exactly as the watcher's
/// autostart does it — <c>Environment.ProcessPath</c> and never a path we guessed. So there is
/// no flag for the path here, and there must not be one: a registration pointing somewhere the
/// human did not run from is a registration he cannot reason about.
/// </summary>
public sealed class McpDebugRegistrationTests
{
    private const string Release = "C:/apps/rocket-reader.exe";

    private const string Debug = "C:/src/bin/Debug/rocket-reader.exe";

    [Fact]
    public void TheDebugRegistrationIsNamedApartFromTheReleaseOne() =>
        Assert.NotEqual(McpRegistrationCommand.ServerName, McpRegistrationCommand.DebugServerName);

    /// <summary>
    /// The two entries live in one file at once. This is the whole purpose: installing the
    /// development build must not be a way of losing the one that works.
    /// </summary>
    [Fact]
    public void BothRegistrationsSurviveInTheSameFile()
    {
        using var home = new TempDataRoot();

        Assert.Equal(0, Command(home, Release).Run(["install"]).ExitCode);
        Assert.Equal(0, Command(home, Debug).Run(["install", "--debug"]).ExitCode);

        var servers = Servers(home);
        Assert.Equal(Release, Command(servers, McpRegistrationCommand.ServerName));
        Assert.Equal(Debug, Command(servers, McpRegistrationCommand.DebugServerName));
    }

    /// <summary>
    /// The debug entry passes the flag on to the server it starts. That flag is what opens the
    /// two gated tools, and it is given at launch rather than by a tool call on purpose: an
    /// agent reading message text somebody else wrote cannot rewrite its own command line, so
    /// the read-only promise of §11 holds by construction and not by review (SPEC §11.1).
    /// </summary>
    [Fact]
    public void TheDebugRegistrationAsksTheServerForTheDebugTools()
    {
        using var home = new TempDataRoot();

        Command(home, Debug).Run(["install", "--debug"]);

        var args = Servers(home)[McpRegistrationCommand.DebugServerName]!["args"]!
            .AsArray()
            .Select(value => value!.GetValue<string>())
            .ToList();

        Assert.Equal([McpStdioServer.Verb, McpStdioServer.DebugFlag], args);
    }

    /// <summary>And the release entry does not, or the gate would be no gate at all.</summary>
    [Fact]
    public void TheReleaseRegistrationDoesNotAskForThem()
    {
        using var home = new TempDataRoot();

        Command(home, Release).Run(["install"]);

        var args = Servers(home)[McpRegistrationCommand.ServerName]!["args"]!
            .AsArray()
            .Select(value => value!.GetValue<string>())
            .ToList();

        Assert.Equal([McpStdioServer.Verb], args);
    }

    /// <summary>
    /// Removing one leaves the other. A human who takes the development build back out is not
    /// asking to lose the registration he reads his chats through.
    /// </summary>
    [Fact]
    public void UninstallingTheDebugEntryLeavesTheReleaseOne()
    {
        using var home = new TempDataRoot();
        Command(home, Release).Run(["install"]);
        Command(home, Debug).Run(["install", "--debug"]);

        Assert.Equal(0, Command(home, Debug).Run(["uninstall", "--debug"]).ExitCode);

        var servers = Servers(home);
        Assert.True(servers.ContainsKey(McpRegistrationCommand.ServerName));
        Assert.False(servers.ContainsKey(McpRegistrationCommand.DebugServerName));
    }

    /// <summary>And the other way round, which is the case a human is likelier to hit.</summary>
    [Fact]
    public void UninstallingTheReleaseEntryLeavesTheDebugOne()
    {
        using var home = new TempDataRoot();
        Command(home, Release).Run(["install"]);
        Command(home, Debug).Run(["install", "--debug"]);

        Assert.Equal(0, Command(home, Release).Run(["uninstall"]).ExitCode);

        var servers = Servers(home);
        Assert.False(servers.ContainsKey(McpRegistrationCommand.ServerName));
        Assert.True(servers.ContainsKey(McpRegistrationCommand.DebugServerName));
    }

    /// <summary>
    /// A flag that is not the one flag there is gets refused and named. An unknown switch that
    /// was quietly ignored would tell a human he registered the debug build when he registered
    /// the release one (SPEC §11).
    /// </summary>
    [Fact]
    public void AnUnknownFlagIsStillRefusedAndNamed()
    {
        using var home = new TempDataRoot();

        var result = Command(home, Debug).Run(["install", "--verbose"]);

        Assert.Equal(1, result.ExitCode);
        Assert.Contains("--verbose", result.Stderr, StringComparison.Ordinal);
    }

    /// <summary>
    /// The client's own folder is what says the client is installed at all (SPEC §11.1), so a
    /// test that did not make it would be testing the skip path instead of the registration.
    /// </summary>
    private static McpRegistrationCommand Command(TempDataRoot home, string executable)
    {
        Directory.CreateDirectory(Path.Combine(home.Root, ClaudeFolder));
        return new McpRegistrationCommand(McpHosts.For(HostPlatform.Windows, home.Root, home.Root), executable);
    }

    private const string ClaudeFolder = "Claude";

    private static JsonObject Servers(TempDataRoot home)
    {
        var path = Path.Combine(home.Root, ClaudeFolder, McpHosts.ClaudeDesktopFileName);

        return JsonNode.Parse(File.ReadAllText(path))!
            .AsObject()["mcpServers"]!
            .AsObject();
    }

    private static string Command(JsonObject servers, string name) =>
        servers[name]!["command"]!.GetValue<string>();
}
