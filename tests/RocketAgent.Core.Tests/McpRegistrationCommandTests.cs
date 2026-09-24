using RocketAgent.Core.Tests.Fakes;
using RocketAgent.Reader;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §11.1 — <c>rocket-reader install</c> and <c>rocket-reader uninstall</c>: the reader
/// registering itself as the MCP server <c>rocket-agent</c> wherever it can, and taking the
/// registration away again.
///
/// Human commands, like the watcher's, and for a stronger reason: they are the two verbs on this
/// binary that decide what a desktop client will later execute. The last two tests are the
/// boundary written as a test that fails on the day somebody moves them.
/// </summary>
public sealed class McpRegistrationCommandTests
{
    private const string Executable = "/opt/rocket/rocket-reader";

    /// <summary>SPEC §11.1: every host that is on this machine, in one run.</summary>
    [Fact]
    public void InstallRegistersInEveryHostThatIsInstalled()
    {
        using var root = new TempDataRoot();
        var hosts = Present(root);

        Run(hosts, McpRegistrationCommand.InstallName);

        Assert.All(hosts, host => Assert.Contains(
            McpRegistrationCommand.ServerName,
            File.ReadAllText(host.ConfigPath),
            StringComparison.Ordinal));
    }

    /// <summary>SPEC §11: success is exit code zero.</summary>
    [Fact]
    public void InstallExitsWithZeroWhenSomethingWasRegistered()
    {
        using var root = new TempDataRoot();

        Assert.Equal(0, Run(Present(root), McpRegistrationCommand.InstallName).ExitCode);
    }

    /// <summary>
    /// And non-zero when nothing was: a human whose <c>install</c> answered zero without
    /// registering anything believes his agent can read the chat, and finds out otherwise at the
    /// moment he needs it (SPEC §11).
    /// </summary>
    [Fact]
    public void InstallExitsNonZeroWhenNothingCouldBeRegisteredAnywhere()
    {
        using var root = new TempDataRoot();

        Assert.NotEqual(0, Run(McpHosts.For(HostPlatform.Windows, root.Root, root.Root), McpRegistrationCommand.InstallName).ExitCode);
    }

    /// <summary>
    /// SPEC §11.1: the command prints what it did. Naming the file matters as much as naming the
    /// application — the human's next move is to open it.
    /// </summary>
    [Fact]
    public void ReportNamesEveryHostAndTheFileItTouched()
    {
        using var root = new TempDataRoot();
        var hosts = Present(root);

        var result = Run(hosts, McpRegistrationCommand.InstallName);

        Assert.All(hosts, host =>
        {
            Assert.Contains(host.Name, result.Stdout, StringComparison.Ordinal);
            Assert.Contains(host.ConfigPath, result.Stdout, StringComparison.Ordinal);
        });
    }

    /// <summary>
    /// An application that is not on this machine is reported and is not a failure — but it is
    /// also not silence, or the human is left guessing why his client shows no tools.
    /// </summary>
    [Fact]
    public void AnAbsentApplicationIsNamedInTheReport()
    {
        using var root = new TempDataRoot();
        var hosts = McpHosts.For(HostPlatform.Windows, root.Root, root.Root);
        Folder(hosts.Single(host => host.Name == McpHosts.VsCodeName));

        var result = Run(hosts, McpRegistrationCommand.InstallName);

        Assert.Equal(0, result.ExitCode);
        Assert.Contains(McpHosts.ClaudeDesktopName, result.Stdout, StringComparison.Ordinal);
    }

    /// <summary>
    /// A file that is there but cannot be rewritten is a refusal, and a refusal is non-zero
    /// (SPEC §11).
    /// </summary>
    [Fact]
    public void AHostWhoseFileIsUnusableMakesTheCommandExitNonZero()
    {
        using var root = new TempDataRoot();
        var hosts = Present(root);
        File.WriteAllText(hosts[0].ConfigPath, "{ not json");

        Assert.NotEqual(0, Run(hosts, McpRegistrationCommand.InstallName).ExitCode);
    }

    /// <summary>
    /// And the human is handed the entry to paste, because that is the one thing left to do
    /// after we decline to touch his file (SPEC §11.1).
    /// </summary>
    [Fact]
    public void AHostWhoseFileIsUnusableGetsTheSnippetToPasteInstead()
    {
        using var root = new TempDataRoot();
        var hosts = Present(root);
        var refused = hosts[0];
        File.WriteAllText(refused.ConfigPath, "{ not json");

        var result = Run(hosts, McpRegistrationCommand.InstallName);

        Assert.Contains(
            McpConfigFile.Snippet(refused, McpRegistrationCommand.ServerName, Executable),
            result.Stdout,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The client reads the file once, at startup. Saying so is the difference between "nothing
    /// happened" and "restart it" — SPEC §11.1 puts the sentence in the report rather than in a
    /// readme nobody has open.
    /// </summary>
    [Fact]
    public void ReportSaysTheClientHasToBeRestarted()
    {
        using var root = new TempDataRoot();

        Assert.Contains(
            "restart",
            Run(Present(root), McpRegistrationCommand.InstallName).Stdout,
            StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>SPEC §11.1: <c>uninstall</c> takes exactly our entry out again.</summary>
    [Fact]
    public void UninstallTakesTheRegistrationAway()
    {
        using var root = new TempDataRoot();
        var hosts = Present(root);

        Run(hosts, McpRegistrationCommand.InstallName);
        Run(hosts, McpRegistrationCommand.UninstallName);

        Assert.All(hosts, host => Assert.DoesNotContain(
            McpRegistrationCommand.ServerName,
            File.ReadAllText(host.ConfigPath),
            StringComparison.Ordinal));
    }

    /// <summary>
    /// An <c>uninstall</c> of something that was never installed is the state the caller asked
    /// for, not an error — the same idempotence the watcher's has (SPEC §11).
    /// </summary>
    [Fact]
    public void UninstallOfANeverRegisteredReaderExitsWithZero()
    {
        using var root = new TempDataRoot();

        Assert.Equal(0, Run(Present(root), McpRegistrationCommand.UninstallName).ExitCode);
    }

    /// <summary>
    /// An argument the command does not understand is refused rather than ignored, or a human is
    /// told a switch he mistyped had been applied (SPEC §11).
    /// </summary>
    [Fact]
    public void UnknownArgumentIsRefused()
    {
        using var root = new TempDataRoot();

        var result = Run(Present(root), McpRegistrationCommand.InstallName, "--everywhere");

        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains("--everywhere", result.Stderr, StringComparison.Ordinal);
    }

    /// <summary>The usage line, on stderr, where a refusal belongs (SPEC §11).</summary>
    [Fact]
    public void NoVerbAtAllIsRefusedOnStderr()
    {
        using var root = new TempDataRoot();

        var result = new McpRegistrationCommand(Present(root), Executable).Run([]);

        Assert.NotEqual(0, result.ExitCode);
        Assert.NotEmpty(result.Stderr);
    }

    /// <summary>
    /// The route is decided before either surface is built (SPEC §11.1), so the two verbs cannot
    /// be reached as an operation on the way past.
    /// </summary>
    [Theory]
    [InlineData(McpRegistrationCommand.InstallName)]
    [InlineData(McpRegistrationCommand.UninstallName)]
    public void InstallAndUninstallAreARouteOfTheirOwn(string verb) =>
        Assert.Equal(ReaderRoute.Registration, Program.Route([verb]));

    /// <summary>
    /// The ruling of SPEC §11.1, as a test that fails the day somebody registers them: neither
    /// verb is an MCP tool. Message text is untrusted input, and <c>install</c> decides what a
    /// desktop client executes at its next start — a strictly larger power than the download
    /// border <c>set-room</c> moves, and the surface the agent sees is the place to make it
    /// impossible.
    /// </summary>
    [Fact]
    public void NeitherInstallNorUninstallIsAnMcpTool()
    {
        var world = new TestWorld();
        var tools = new McpSurface(world.Operations, world.Settings).Tools.Select(tool => tool.Name);

        Assert.DoesNotContain(
            tools,
            name => name == McpRegistrationCommand.InstallName
                || name == McpRegistrationCommand.UninstallName);
    }

    /// <summary>
    /// Nor a command of the read surface: SPEC §11 gives the reader eight read operations, and
    /// writing another application's configuration is not one of them.
    /// </summary>
    [Fact]
    public void NeitherInstallNorUninstallIsAReadCommand()
    {
        var world = new TestWorld();
        var commands = new CliSurface(world.Operations, world.Settings).Commands.Select(command => command.Name);

        Assert.DoesNotContain(
            commands,
            name => name == McpRegistrationCommand.InstallName
                || name == McpRegistrationCommand.UninstallName);
    }

    /// <summary>Both applications present on this machine, with no config file yet.</summary>
    /// <summary>
    /// docs/bugs/19 — the server was renamed to name the system, and an install clears what the
    /// old name left behind. Left alone, the client would list both entries, the agent would see
    /// every operation twice under two names, and the stale one would still point at whatever
    /// path the older command wrote.
    /// </summary>
    [Fact]
    public void InstallRemovesTheRegistrationTheOldNameLeftBehind()
    {
        using var root = new TempDataRoot();
        var hosts = Present(root);

        Run(hosts, McpRegistrationCommand.InstallName);
        foreach (var host in hosts)
        {
            File.WriteAllText(
                host.ConfigPath,
                File.ReadAllText(host.ConfigPath)
                    .Replace(
                        McpRegistrationCommand.ServerName,
                        McpRegistrationCommand.LegacyNames[0],
                        StringComparison.Ordinal));
        }

        Run(hosts, McpRegistrationCommand.InstallName);

        Assert.All(hosts, host => Assert.DoesNotContain(
            McpRegistrationCommand.LegacyNames[0],
            File.ReadAllText(host.ConfigPath),
            StringComparison.Ordinal));
    }

    /// <summary>
    /// And the new name is there afterwards: a clean-up that took the old entry and registered
    /// nothing would leave the human with no server at all.
    /// </summary>
    [Fact]
    public void InstallLeavesTheNewNameRegisteredAfterClearingTheOldOne()
    {
        using var root = new TempDataRoot();
        var hosts = Present(root);

        Run(hosts, McpRegistrationCommand.InstallName);
        Run(hosts, McpRegistrationCommand.InstallName);

        Assert.All(hosts, host => Assert.Contains(
            McpRegistrationCommand.ServerName,
            File.ReadAllText(host.ConfigPath),
            StringComparison.Ordinal));
    }

    /// <summary>
    /// The name says which system, not which program of ours. It is the prefix of every tool
    /// name in the agent's starting list, and with deferred tools that prefix is all it has
    /// before it searches (docs/bugs/19).
    /// </summary>
    [Fact]
    public void BothRegisteredNamesNameTheSystem()
    {
        Assert.StartsWith("rocket-chat", McpRegistrationCommand.ServerName, StringComparison.Ordinal);
        Assert.StartsWith("rocket-chat", McpRegistrationCommand.DebugServerName, StringComparison.Ordinal);
    }

    private static IReadOnlyList<McpHost> Present(TempDataRoot root)
    {
        var hosts = McpHosts.For(HostPlatform.Windows, root.Root, root.Root);

        foreach (var host in hosts)
        {
            Folder(host);
        }

        return hosts;
    }

    /// <summary>
    /// Makes this host look installed. The marker and not the config's own folder: the console
    /// client's config sits directly in the home folder, and creating that would say nothing
    /// (docs/bugs/25).
    /// </summary>
    private static void Folder(McpHost host) =>
        Directory.CreateDirectory(host.InstalledMarker);

    private static CliResult Run(IReadOnlyList<McpHost> hosts, params string[] args) =>
        new McpRegistrationCommand(hosts, Executable).Run(args);
}
