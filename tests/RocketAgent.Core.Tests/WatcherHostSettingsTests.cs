using System.Text;
using RocketAgent.Watcher;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §3 — the watcher is the process the whole of <c>settings.ini</c> is written for, so it
/// reads all four kinds of section: <c>[server]</c>, <c>[watcher]</c>, <c>[agent]</c> and every
/// <c>[category.*]</c>. A key read wrongly here is invisible in the running system: a watcher
/// polling on the wrong interval, or one working "without agents", looks like a watcher with
/// nothing to do.
///
/// The file is written to a temp path and deleted after, so the real <c>%APPDATA%</c> is never
/// touched.
/// </summary>
public sealed class WatcherHostSettingsTests : IDisposable
{
    private static readonly Encoding Utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    private readonly string _path = Path.Combine(
        Path.GetTempPath(),
        $"rocket-watcher-settings-{Guid.NewGuid():N}.ini");

    /// <summary>The file of SPEC §3, verbatim.</summary>
    private const string Complete = """
        [server]
        url     = https://workzone.chat/
        user_id = usr-me-77
        token   = tkn_S3cr3t_9f2aQx

        [watcher]
        poll_seconds      = 60    ; как часто вотчер спрашивает rooms.get
        freshness_seconds = 3
        backfill_pages    = 1
        recent_depth      = 200
        deletes_minutes   = 60
        digest_hours      = 24
        digest_max        = 300
        output_max_chars  = 20000
        message_max_chars = 4000

        [agent]
        classifier = claude -p --output-format json
        executor   = claude -p

        [category.action]
        description = Нужно что-то сделать прямо сейчас, действие технически выполнимо автоматически
        mode        = execute

        [category.question]
        description = От меня нужен ответ, решение или ручное действие
        mode        = ask

        [category.notice]
        description = Мне надо просто знать, что это произошло; действий не требуется
        mode        = notify

        [category.digest]
        description = Чат, где я наблюдатель: статусы и новости, которые меня прямо не касаются
        mode        = digest
        """;

    public void Dispose() => File.Delete(_path);

    /// <summary>
    /// <c>[server]</c> whole: the watcher holds the token like the reader does, and a url read
    /// past its trailing slash or a user id off by a character is a client that authenticates as
    /// nobody (SPEC §3, §5).
    /// </summary>
    [Fact]
    public void ServerSectionBecomesTheCredentials()
    {
        var credentials = Written(Complete).Credentials;

        Assert.Equal(
            new ServerCredentials
            {
                BaseUrl = new Uri("https://workzone.chat/"),
                UserId = "usr-me-77",
                Token = "tkn_S3cr3t_9f2aQx",
            },
            credentials);
    }

    /// <summary>
    /// <c>poll_seconds</c> is the cadence of §9, and the trailing <c>;</c> comment SPEC §3 puts
    /// on that very line is not part of the number.
    /// </summary>
    [Fact]
    public void WatcherSectionGivesThePollInterval()
    {
        Assert.Equal(60, Written(Complete).Watcher.PollSeconds);
    }

    /// <summary>
    /// The ceilings of §10 come off the same section — the digest batch is cut to
    /// <c>digest_max</c>, and a default silently used in place of the file would make the cut
    /// happen somewhere the file does not say.
    /// </summary>
    [Fact]
    public void WatcherSectionGivesTheDigestCeiling()
    {
        Assert.Equal(300, Written(Complete).Watcher.DigestMax);
    }

    [Fact]
    public void AgentSectionGivesTheClassifierCommand()
    {
        Assert.Equal("claude -p --output-format json", Written(Complete).Agent.Classifier);
    }

    [Fact]
    public void AgentSectionGivesTheExecutorCommand()
    {
        Assert.Equal("claude -p", Written(Complete).Agent.Executor);
    }

    /// <summary>Every <c>[category.*]</c> section is a category the classifier is offered (§10).</summary>
    [Fact]
    public void EveryCategorySectionOfTheFileIsRead()
    {
        var names = Written(Complete).Agent.Categories.Select(category => category.Name);

        Assert.Equal(new[] { "action", "question", "notice", "digest" }, names);
    }

    /// <summary>
    /// SPEC §10: without the classifier and the executor the watcher refuses to start, exactly
    /// like it does without a token. Running quietly "without agents" would switch off half of
    /// what it is for, and nothing in the running system would say so.
    /// </summary>
    [Fact]
    public void MissingAgentSectionStopsTheWatcherFromStarting()
    {
        var file = Without(Complete, "[agent]", "executor   = claude -p");

        Assert.Throws<CacheUnavailableException>(() => WatcherHostSettings.Read(Saved(file)));
    }

    /// <summary>And the refusal names the section, or the human has nothing to go on.</summary>
    [Fact]
    public void MissingAgentSectionRefusalNamesTheSection()
    {
        var file = Without(Complete, "[agent]", "executor   = claude -p");

        var error = Assert.Throws<CacheUnavailableException>(
            () => WatcherHostSettings.Read(Saved(file)));

        Assert.Contains("agent", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// A required key of <c>[server]</c> is the same kind of refusal: a watcher started without
    /// a token would run its whole loop against 401s (SPEC §3, §5).
    /// </summary>
    [Fact]
    public void MissingTokenStopsTheWatcherFromStarting()
    {
        var file = Complete.Replace("token   = tkn_S3cr3t_9f2aQx", string.Empty, StringComparison.Ordinal);

        Assert.Throws<CacheUnavailableException>(() => WatcherHostSettings.Read(Saved(file)));
    }

    /// <summary>Everything between two markers, inclusive, taken out of the file.</summary>
    private static string Without(string file, string from, string to)
    {
        var start = file.IndexOf(from, StringComparison.Ordinal);
        var end = file.IndexOf(to, StringComparison.Ordinal) + to.Length;
        return file[..start] + file[end..];
    }

    /// <summary>
    /// The optional keys of <c>[watcher]</c> read back as written. There is a defect behind this
    /// test: <c>notify_max_age_minutes</c> was documented in SPEC §3, written into the live
    /// settings file and never parsed at all — it worked only because the value in the file
    /// happened to equal the default. A key nobody reads looks exactly like a key that has no
    /// effect, so each of them is named here.
    /// </summary>
    [Fact]
    public void TheOptionalWatcherKeysAreRead()
    {
        var settings = Written(Complete.Replace(
            "message_max_chars = 4000",
            """
            message_max_chars = 4000
            notify_max_age_minutes   = 15
            queue_max_age_hours      = 3
            reader_max_pages         = 2
            silence_minutes       = 7
            experimental_auto_triage = false
            """,
            StringComparison.Ordinal)).Watcher;

        Assert.Equal(15, settings.NotifyMaxAgeMinutes);
        Assert.Equal(3, settings.QueueMaxAgeHours);
        Assert.Equal(2, settings.ReaderMaxPages);
        Assert.Equal(7, settings.SilenceMinutes);
        Assert.False(settings.ExperimentalAutoTriage);
    }

    /// <summary>
    /// Absent, each falls back on what <see cref="WatcherSettings"/> itself declares — the file
    /// of an earlier build has to keep starting (SPEC §3).
    /// </summary>
    [Fact]
    public void TheOptionalWatcherKeysMayBeAbsent()
    {
        var settings = Written(Complete).Watcher;
        var declared = new WatcherSettings();

        Assert.Equal(declared.NotifyMaxAgeMinutes, settings.NotifyMaxAgeMinutes);
        Assert.Equal(declared.QueueMaxAgeHours, settings.QueueMaxAgeHours);
        Assert.Equal(declared.ReaderMaxPages, settings.ReaderMaxPages);
        Assert.Equal(declared.SilenceMinutes, settings.SilenceMinutes);
        Assert.Equal(declared.ExperimentalAutoTriage, settings.ExperimentalAutoTriage);
    }

    /// <summary>
    /// A value that is not true or false is a refusal and never a quiet fallback: a switch over
    /// whether the client spends money on its own is the last place to guess at (SPEC §3).
    /// </summary>
    [Fact]
    public void AnUnusableSwitchIsRefused()
    {
        var error = Assert.Throws<CacheUnavailableException>(() => Written(Complete.Replace(
            "message_max_chars = 4000",
            "message_max_chars = 4000\nexperimental_auto_triage = yes",
            StringComparison.Ordinal)));

        Assert.Contains("experimental_auto_triage", error.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// docs/bugs/26 — the kinds are read as a list, and the words are the ones the file writes.
    /// </summary>
    [Fact]
    public void TheToastKindsAreReadAsAList()
    {
        var settings = Written(WithKinds("agent_done, agent_failed")).Watcher;

        Assert.Equal(
            [NotificationKind.AgentDone, NotificationKind.AgentFailed],
            settings.NotifyKinds);
    }

    /// <summary>
    /// A key written with nothing after it means no toasts at all — the client goes on reading,
    /// remembering and raising runs, it just stops interrupting.
    /// </summary>
    [Fact]
    public void AnEmptyListOfKindsRaisesNoToasts()
    {
        Assert.Empty(Written(WithKinds(string.Empty)).Watcher.NotifyKinds);
    }

    /// <summary>
    /// An unknown word is a refusal. A misspelt kind would otherwise turn a toast off silently,
    /// and a toast that is simply missing looks exactly like a message that never arrived
    /// (SPEC §2).
    /// </summary>
    [Fact]
    public void AnUnknownToastKindIsRefused()
    {
        var error = Assert.Throws<CacheUnavailableException>(() => Written(WithKinds("agent_done, toast")));

        Assert.Contains("notify_kinds", error.Message, StringComparison.Ordinal);
        Assert.Contains("toast", error.Message, StringComparison.Ordinal);
    }

    private static string WithKinds(string list) => Complete.Replace(
        "message_max_chars = 4000",
        $"message_max_chars = 4000\nnotify_kinds = {list}",
        StringComparison.Ordinal);

    /// <summary>The settings this file parses into.</summary>
    private WatcherHostSettings Written(string file) => WatcherHostSettings.Read(Saved(file));

    /// <summary>Puts the text on disk and hands back the path.</summary>
    private string Saved(string file)
    {
        File.WriteAllText(_path, file, Utf8);
        return _path;
    }
}
