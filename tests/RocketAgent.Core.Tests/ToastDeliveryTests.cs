using RocketAgent.Core.Tests.Fakes;
using RocketAgent.Watcher;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §2 — what actually shows the toast, and what happens when it cannot.
///
/// Three tools and no fourth: the native API on Windows, <c>osascript</c> on macOS,
/// <c>notify-send</c> on Linux. The choice is made once, at the composition root, from the system
/// it is handed — which is why these tests can ask for the Linux wiring while running on Windows.
///
/// No test here starts a process: the two command-driven tools go through
/// <see cref="RecordingLauncher"/>, and what is asserted is which command line would have been
/// started. The native Windows path cannot be exercised at all from a <c>net10.0</c> test
/// assembly — see <see cref="WindowsToastRefusesLoudlyOnABuildWithoutTheWindowsApi"/>.
/// </summary>
public sealed class ToastDeliveryTests
{
    private static readonly Notification Toast = new()
    {
        Kind = NotificationKind.Message,
        Room = "CRM Фронтенд",
        Text = "@i.zviagintsev посмотри падение сборки",
    };

    [Fact]
    public async Task MacOsToastIsShownByOsascript()
    {
        var launcher = new RecordingLauncher();

        await ShownAsync(HostPlatform.MacOs, launcher);

        Assert.Equal(OsascriptToast.Executable, launcher.Started.Single().FileName);
    }

    [Fact]
    public async Task LinuxToastIsShownByNotifySend()
    {
        var launcher = new RecordingLauncher();

        await ShownAsync(HostPlatform.Linux, launcher);

        Assert.Equal(NotifySendToast.Executable, launcher.Started.Single().FileName);
    }

    /// <summary>
    /// SPEC §2: the toast carries the room and the gist wherever it is shown, so the command line
    /// has to carry them too — a <c>notify-send</c> called with a title and nothing else is a
    /// toast that says a thing happened.
    /// </summary>
    [Fact]
    public async Task ToastCommandCarriesTheRoomAndTheGist()
    {
        var launcher = new RecordingLauncher();

        await ShownAsync(HostPlatform.Linux, launcher);

        var line = RecordingLauncher.Line(launcher.Started.Single());
        Assert.Contains(Toast.Room, line, StringComparison.Ordinal);
        Assert.Contains(Toast.Text, line, StringComparison.Ordinal);
    }

    /// <summary>
    /// SPEC §2: the title is the first positional argument of <c>notify-send</c> — its summary —
    /// and the room and the gist follow it in the body. Where the two land is the whole of bug
    /// 01 on this system: a body handed over as the summary would leave the toast titled by the
    /// gist and the kind nowhere.
    /// </summary>
    [Fact]
    public async Task LinuxToastPutsTheKindWhereNotifySendPutsTheSummary()
    {
        var launcher = new RecordingLauncher();

        await ShownAsync(HostPlatform.Linux, launcher);

        var arguments = launcher.Started.Single().Arguments;
        Assert.Equal("Новое сообщение", arguments[^2]);
        Assert.Equal($"{Toast.Room}\n{Toast.Text}", arguments[^1]);
    }

    /// <summary>
    /// SPEC §2, macOS: <c>display notification</c> takes a title and a subtitle as well as the
    /// body, so the same three parts land in three slots there — the kind on top, the room under
    /// it, the gist in the body.
    /// </summary>
    [Fact]
    public async Task MacOsToastPutsTheKindInTheTitleAndTheRoomInTheSubtitle()
    {
        var launcher = new RecordingLauncher();

        await ShownAsync(HostPlatform.MacOs, launcher);

        var script = launcher.Started.Single().Arguments[^1];
        Assert.Contains("with title \"Новое сообщение\"", script, StringComparison.Ordinal);
        Assert.Contains("subtitle \"CRM Фронтенд\"", script, StringComparison.Ordinal);
    }

    /// <summary>
    /// SPEC §2 as it now stands: on Windows the toast is the native API, not a command line. A
    /// composition that reached for PowerShell here would be the decision the spec has just
    /// reversed.
    /// </summary>
    [Fact]
    public void WindowsToastIsShownByTheNativeApiAndNotByACommand()
    {
        var display = WatcherPlatform.ToastDisplay(HostPlatform.Windows, new RecordingLauncher(), Pictures);

        Assert.IsType<WindowsToastDisplay>(display);
    }

    /// <summary>
    /// The one place the running system is read at all (SPEC §2). Everything below takes it as an
    /// argument.
    /// </summary>
    [Fact]
    public void CurrentSystemIsTheOneTheProcessRunsOn()
    {
        var expected = OperatingSystem.IsWindows()
            ? HostPlatform.Windows
            : OperatingSystem.IsMacOS()
                ? HostPlatform.MacOs
                : HostPlatform.Linux;

        Assert.Equal(expected, HostSystem.Current);
    }

    /// <summary>
    /// SPEC §2: «отсутствие средства уведомлений — не отказ». A <c>notify-send</c> that is not
    /// installed throws when it is started, and the collector goes on — a skipped toast is an
    /// inconvenience, a stopped collector is lost messages.
    /// </summary>
    [Fact]
    public async Task MissingNotificationToolIsNotARefusal()
    {
        var launcher = new RecordingLauncher { Failure = new InvalidOperationException("notify-send not found") };

        var thrown = await Record.ExceptionAsync(() => ShownAsync(HostPlatform.Linux, launcher));

        Assert.Null(thrown);
    }

    /// <summary>And it says so in the log, or the toast is simply missing with no explanation.</summary>
    [Fact]
    public async Task ReasonAToastCouldNotBeShownGoesToTheLog()
    {
        var launcher = new RecordingLauncher { Failure = new InvalidOperationException("notify-send not found") };
        var log = new CollectingLog();

        await ShownAsync(HostPlatform.Linux, launcher, log);

        Assert.Contains(log.Messages, line => line.Contains("notify-send not found", StringComparison.Ordinal));
    }

    /// <summary>
    /// One toast that could not be shown does not take the ones behind it with it: the queue is
    /// drained to the end (SPEC §2).
    /// </summary>
    [Fact]
    public async Task ToastThatCouldNotBeShownDoesNotStopTheNextOne()
    {
        var launcher = new RecordingLauncher { Failure = new InvalidOperationException("notify-send not found") };
        var queue = Queue(HostPlatform.Linux, launcher, new CollectingLog());

        queue.Post(Toast);
        queue.Post(Toast with { Text = "и второе" });
        await queue.DrainAsync();

        Assert.Equal(2, launcher.Started.Count);
    }

    /// <summary>
    /// SPEC §2: «тост отправляется вне такта». Posting costs nothing and starts nothing — the
    /// system tool is reached only when the host drains the queue beside the loop.
    /// </summary>
    [Fact]
    public void PostingAToastStartsNothingByItself()
    {
        var launcher = new RecordingLauncher();
        var queue = Queue(HostPlatform.Linux, launcher, new CollectingLog());

        queue.Post(Toast);

        Assert.Empty(launcher.Started);
    }

    /// <summary>
    /// The watcher assembled without the Windows API — the framework-neutral build — refuses out
    /// loud rather than doing nothing. A silent no-op there is a watcher that looks installed and
    /// never says a word, and this test assembly targets <c>net10.0</c>, so it holds exactly that
    /// build.
    /// </summary>
    /// <summary>
    /// SPEC §2: a build says whether it carries the toast at all, and the framework-neutral one
    /// says no. That answer is what the watcher refuses to start on, so a person cannot run the
    /// wrong binary on Windows and be told about it one log line per notification — which is how
    /// a live run went: it collected, it classified, and it never made a sound.
    ///
    /// This assembly targets net10.0, so the build it holds is exactly that one.
    /// </summary>
    [Fact]
    public void TheFrameworkNeutralBuildSaysItHasNoToast()
    {
        Assert.False(WatcherPlatform.ToastsAvailable);
    }

    [Fact]
    public async Task WindowsToastRefusesLoudlyOnABuildWithoutTheWindowsApi()
    {
        await Assert.ThrowsAsync<PlatformNotSupportedException>(
            () => new WindowsToastDisplay(Pictures).ShowAsync(Toast));
    }

    /// <summary>The pictures the composition root hands the toast tool (SPEC §2, ToastIconTests).</summary>
    private static readonly ToastPictures Pictures = new()
    {
        IconPath = @"X:\fake-appdata\Igor Zviagintsev\Rocket Agent\icon.png",
        MascotPath = @"X:\fake-appdata\Igor Zviagintsev\Rocket Agent\mascot.png",
    };

    /// <summary>The queue of SPEC §2 over the tool of the given system.</summary>
    private static NotificationQueue Queue(HostPlatform platform, RecordingLauncher launcher, CollectingLog log) =>
        new(WatcherPlatform.ToastDisplay(platform, launcher, Pictures), log, TestWorld.NoAvatars(log));

    /// <summary>Posts one toast and lets the host show it, exactly as the loop would.</summary>
    private static async Task ShownAsync(
        HostPlatform platform,
        RecordingLauncher launcher,
        CollectingLog? log = null)
    {
        var queue = Queue(platform, launcher, log ?? new CollectingLog());
        queue.Post(Toast);
        await queue.DrainAsync();
    }
}
