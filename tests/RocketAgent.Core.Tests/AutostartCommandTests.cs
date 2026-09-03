using RocketAgent.Core.Tests.Fakes;
using RocketAgent.Reader;
using RocketAgent.Watcher;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §11 — <c>rocket-watcher install</c> and <c>rocket-watcher uninstall</c>: human commands,
/// like <c>set-room</c>, and deliberately not part of the MCP surface. An agent reading untrusted
/// message text has no business registering or removing a service on the machine it runs on, and
/// the surface that agent sees is the place to make that impossible.
///
/// The service manager itself is <see cref="StubAutostart"/>: the exit codes of §11 and the two
/// idempotence rules are decidable without a scheduler.
/// </summary>
public sealed class AutostartCommandTests
{
    [Fact]
    public async Task InstallRegistersTheAutostart()
    {
        var autostart = new StubAutostart();

        await Run(autostart, AutostartCommand.InstallName);

        Assert.True(autostart.Installed);
    }

    [Fact]
    public async Task UninstallTakesTheAutostartAway()
    {
        var autostart = new StubAutostart { Installed = true };

        await Run(autostart, AutostartCommand.UninstallName);

        Assert.False(autostart.Installed);
    }

    /// <summary>SPEC §11: success is exit code zero.</summary>
    [Fact]
    public async Task SuccessfulInstallExitsWithZero()
    {
        var result = await Run(new StubAutostart(), AutostartCommand.InstallName);

        Assert.Equal(0, result.ExitCode);
    }

    /// <summary>
    /// And <c>uninstall</c> of something that was never installed is a success too (SPEC §11):
    /// it is the state the caller asked for.
    /// </summary>
    [Fact]
    public async Task UninstallOfANotInstalledAutostartExitsWithZero()
    {
        var result = await Run(new StubAutostart { Installed = false }, AutostartCommand.UninstallName);

        Assert.Equal(0, result.ExitCode);
    }

    /// <summary>
    /// A refusal is non-zero, or a script carries on believing the watcher comes up at the next
    /// logon and finds out days later that it does not (SPEC §11).
    /// </summary>
    [Fact]
    public async Task RefusedInstallExitsNonZero()
    {
        var autostart = new StubAutostart { Failure = new InvalidOperationException("scheduler said no") };

        var result = await Run(autostart, AutostartCommand.InstallName);

        Assert.NotEqual(0, result.ExitCode);
    }

    /// <summary>And the reason is on stderr, where a refusal belongs (SPEC §11).</summary>
    [Fact]
    public async Task ReasonAnInstallWasRefusedGoesToStderr()
    {
        var autostart = new StubAutostart { Failure = new InvalidOperationException("scheduler said no") };

        var result = await Run(autostart, AutostartCommand.InstallName);

        Assert.Contains("scheduler said no", result.Stderr, StringComparison.Ordinal);
    }

    /// <summary>
    /// SPEC §11: the two commands are not on the MCP surface, and this test is here to fail on
    /// the day somebody adds them — that is the only way the boundary stays a boundary.
    /// </summary>
    [Fact]
    public void NeitherInstallNorUninstallIsAnMcpTool()
    {
        var world = new TestWorld();
        var tools = new McpSurface(world.Operations, world.Settings).Tools.Select(tool => tool.Name);

        Assert.DoesNotContain(
            tools,
            name => name == AutostartCommand.InstallName || name == AutostartCommand.UninstallName);
    }

    /// <summary>
    /// Nor are they commands of the reader's read surface: SPEC §11 gives it eight read
    /// operations, and registering a service is not one of them. The reader has an
    /// <c>install</c> of its own — the MCP registration of §11.1 — and it is kept off that same
    /// list for the same reason, by a route decided before the surface is built.
    /// </summary>
    [Fact]
    public void NeitherInstallNorUninstallIsAReaderCommand()
    {
        var world = new TestWorld();
        var commands = new CliSurface(world.Operations, world.Settings)
            .Commands
            .Select(command => command.Name);

        Assert.DoesNotContain(
            commands,
            name => name == AutostartCommand.InstallName || name == AutostartCommand.UninstallName);
    }

    private static Task<WatcherCliResult> Run(StubAutostart autostart, string verb) =>
        new AutostartCommand(autostart, new CollectingLog()).RunAsync([verb]);
}
