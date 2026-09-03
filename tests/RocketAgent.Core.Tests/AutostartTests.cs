using RocketAgent.Core.Tests.Fakes;
using RocketAgent.Watcher;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §2, §11 — the third platform branch: the service manager that starts the watcher at
/// logon. Scheduled Task on Windows, LaunchAgent on macOS, systemd user unit on Linux, chosen
/// once at the composition root from the system it is handed.
///
/// Nothing here touches the real scheduler, the real registry or the real Start Menu: every
/// manager is driven through <see cref="RecordingLauncher"/>, and the folder the registration
/// would be written under is a throwaway one (<see cref="TempDataRoot"/>). What is asserted is
/// which command line the watcher would have run.
/// </summary>
public sealed class AutostartTests
{
    /// <summary>
    /// SPEC §2: a Scheduled Task, and a task at logon — not at boot and not on a timer. The
    /// watcher is a per-user collector holding that user's token.
    /// </summary>
    [Fact]
    public async Task WindowsInstallRegistersALogonTaskWithTheScheduler()
    {
        using var root = new TempDataRoot();
        var launcher = new RecordingLauncher();

        await Windows(root, launcher).InstallAsync();

        Assert.Contains(
            launcher.To(ScheduledTaskAutostart.Scheduler),
            command => Line(command).Contains("onlogon", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// SPEC §2: «ярлык с AUMID нужен при любом способе» — without it Windows signs the toast with
    /// somebody else's name or does not show it at all, and <c>install</c> is where the shortcut
    /// is made because a registration is happening anyway.
    /// </summary>
    [Fact]
    public async Task WindowsInstallAlsoCreatesTheStartMenuShortcut()
    {
        using var root = new TempDataRoot();
        var launcher = new RecordingLauncher();

        await Windows(root, launcher).InstallAsync();

        Assert.Contains(
            launcher.Started,
            command => Line(command).Contains(ToastIdentity.ShortcutFileName, StringComparison.Ordinal));
    }

    /// <summary>
    /// And it is stamped with the very AUMID the toast is sent under — two strings that have to
    /// be one, or the shortcut signs a name no toast ever uses (SPEC §2).
    /// </summary>
    [Fact]
    public async Task ShortcutIsStampedWithTheAumidTheToastIsSentUnder()
    {
        using var root = new TempDataRoot();
        var launcher = new RecordingLauncher();

        await Windows(root, launcher).InstallAsync();

        Assert.Contains(
            launcher.Started,
            command => Line(command).Contains(WindowsToastDisplay.Aumid, StringComparison.Ordinal));
    }

    /// <summary>SPEC §11: <c>uninstall</c> takes the registration away again.</summary>
    [Fact]
    public async Task WindowsUninstallRemovesTheLogonTask()
    {
        using var root = new TempDataRoot();
        var launcher = new RecordingLauncher { ExitCode = _ => 0 };

        await Windows(root, launcher).UninstallAsync();

        Assert.Contains(
            launcher.To(ScheduledTaskAutostart.Scheduler),
            command => Line(command).Contains("/delete", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// SPEC §11: a second <c>install</c> leaves one registration and does not fail. A human who
    /// is not sure re-runs the command, and two logon tasks would mean two collectors over one
    /// database (SPEC §1).
    /// </summary>
    [Fact]
    public async Task SecondInstallLeavesOneRegistration()
    {
        using var root = new TempDataRoot();
        var launcher = new RecordingLauncher();

        // A scheduler with a memory: /query answers "there is one" only once a task was created.
        launcher.ExitCode = command =>
            Line(command).Contains("/query", StringComparison.OrdinalIgnoreCase)
            && !launcher.Started.SkipLast(1).Any(Creates)
                ? 1
                : 0;

        var autostart = Windows(root, launcher);
        await autostart.InstallAsync();
        await autostart.InstallAsync();

        Assert.Single(launcher.Started, Creates);
    }

    /// <summary>
    /// SPEC §2: one service manager per system and no fourth — and the branch is taken from the
    /// system that is handed in, not from the one underfoot, which is what lets all three be
    /// checked from one machine.
    /// </summary>
    [Theory]
    [InlineData(HostPlatform.Windows, typeof(ScheduledTaskAutostart))]
    [InlineData(HostPlatform.MacOs, typeof(LaunchAgentAutostart))]
    [InlineData(HostPlatform.Linux, typeof(SystemdUserAutostart))]
    public void AutostartIsTheServiceManagerOfTheGivenSystem(HostPlatform platform, Type manager)
    {
        using var root = new TempDataRoot();

        Assert.IsType(manager, Chosen(platform, root));
    }

    private static bool Creates(ExternalCommand command) =>
        command.FileName.Contains(ScheduledTaskAutostart.Scheduler, StringComparison.OrdinalIgnoreCase)
        && Line(command).Contains("/create", StringComparison.OrdinalIgnoreCase);

    private static string Line(ExternalCommand command) => RecordingLauncher.Line(command);

    /// <summary>The manager of the given system, as the composition root would pick it.</summary>
    private static IAutostart Chosen(HostPlatform platform, TempDataRoot root) =>
        WatcherPlatform.Autostart(platform, Target(root), new RecordingLauncher(), new CollectingLog());

    private static IAutostart Windows(TempDataRoot root, RecordingLauncher launcher) =>
        new ScheduledTaskAutostart(Target(root), launcher, new CollectingLog());

    /// <summary>
    /// A throwaway stand-in for <c>%APPDATA%</c> — the Start Menu of the machine running the
    /// tests is never written to.
    /// </summary>
    private static AutostartTarget Target(TempDataRoot root) => new()
    {
        ExecutablePath = Path.Combine(root.Root, "rocket-watcher.exe"),
        UserRoot = root.Root,
    };
}
