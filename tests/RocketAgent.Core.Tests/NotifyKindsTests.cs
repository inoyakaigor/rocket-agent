using RocketAgent.Core.Tests.Fakes;
using RocketAgent.Watcher;

namespace RocketAgent.Core.Tests;

/// <summary>
/// docs/bugs/26 — which toasts are raised at all (SPEC §2, §3).
///
/// A toast is the one thing this client does outward without being asked; everything else it
/// reads and writes into the cache. So it is the part that has to have a switch, and the switch
/// is over kinds because that is already the difference a person cares about: a message somebody
/// wrote, against the report of a run that finished.
///
/// The filter sits in the queue and not at the two producers. A rule each producer applies for
/// itself is a rule the third one will not.
/// </summary>
public sealed class NotifyKindsTests
{
    private static readonly ToastPictures Pictures = new()
    {
        IconPath = @"X:\fake-appdata\Igor Zviagintsev\Rocket Agent\icon.png",
        MascotPath = @"X:\fake-appdata\Igor Zviagintsev\Rocket Agent\mascot.png",
    };

    /// <summary>
    /// The case the key was asked for: nothing about the correspondence, everything about what
    /// the agent did.
    /// </summary>
    [Fact]
    public async Task AKindLeftOutOfTheListIsNeverShown()
    {
        var launcher = new RecordingLauncher();

        await ShownAsync(launcher, [NotificationKind.AgentDone], NotificationKind.Message);

        Assert.Empty(launcher.Started);
    }

    /// <summary>And the kinds that are in it are shown exactly as before.</summary>
    [Fact]
    public async Task AKindInTheListIsShownAsBefore()
    {
        var launcher = new RecordingLauncher();

        await ShownAsync(launcher, [NotificationKind.AgentDone], NotificationKind.AgentDone);

        Assert.Single(launcher.Started);
    }

    /// <summary>
    /// Dropped before the queue and not on the way out of it: a toast nobody asked for would
    /// otherwise still have its avatar fetched in the drain, which is a request (SPEC §9).
    /// </summary>
    [Fact]
    public void ADroppedToastIsNotEvenQueued()
    {
        var log = new CollectingLog();
        var queue = Queue(new RecordingLauncher(), log, [NotificationKind.AgentFailed]);

        queue.Post(Toast(NotificationKind.Message));

        Assert.Empty(log.Lines);
    }

    /// <summary>
    /// With no key in the file every kind is raised — the behaviour the client had before the
    /// key existed. A key that silently switched off half the toasts when it appeared would be
    /// docs/bugs/15 all over again.
    /// </summary>
    [Fact]
    public void WithoutTheKeyEveryKindIsStillRaised()
    {
        Assert.Equal(NotificationKinds.All, new WatcherSettings().NotifyKinds);
    }

    /// <summary>
    /// Every kind of SPEC §2 can be named in the file. A kind with no word for it would be one
    /// that cannot be switched off, and nothing would say why.
    /// </summary>
    [Theory]
    [InlineData(NotificationKind.Message, "message")]
    [InlineData(NotificationKind.AgentDone, "agent_done")]
    [InlineData(NotificationKind.AgentWaitingUser, "agent_waiting_user")]
    [InlineData(NotificationKind.AgentFailed, "agent_failed")]
    public void EveryKindHasAWordAndReadsBackAsItself(NotificationKind kind, string raw)
    {
        Assert.Equal(raw, NotificationKinds.ToRaw(kind));
        Assert.True(NotificationKinds.TryParse(raw, out var parsed));
        Assert.Equal(kind, parsed);
    }

    /// <summary>
    /// An empty list means no toasts at all, and the client goes on doing everything else. That
    /// is a state worth being able to ask for — not every quiet week is a week off.
    /// </summary>
    [Fact]
    public async Task AnEmptyListShowsNothingAtAll()
    {
        var launcher = new RecordingLauncher();

        foreach (var kind in NotificationKinds.All)
        {
            await ShownAsync(launcher, [], kind);
        }

        Assert.Empty(launcher.Started);
    }

    private static Notification Toast(NotificationKind kind) => new()
    {
        Kind = kind,
        Room = "CRM Фронтенд",
        Text = "@i.zviagintsev посмотри падение сборки",
    };

    private static NotificationQueue Queue(
        RecordingLauncher launcher,
        CollectingLog log,
        IReadOnlyList<NotificationKind> kinds) =>
        new(
            WatcherPlatform.ToastDisplay(HostPlatform.Linux, launcher, Pictures),
            log,
            TestWorld.NoAvatars(log),
            kinds);

    private static async Task ShownAsync(
        RecordingLauncher launcher,
        IReadOnlyList<NotificationKind> allowed,
        NotificationKind posted)
    {
        var queue = Queue(launcher, new CollectingLog(), allowed);
        queue.Post(Toast(posted));
        await queue.DrainAsync();
    }
}
