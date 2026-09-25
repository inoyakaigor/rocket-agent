using System.Text;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §3 — the <c>[agent]</c> section and the <c>[category.*]</c> sections. Everything the two
/// steps of §10 are steered by comes off this file, and a value read wrongly here is invisible:
/// a category the classifier cannot tell apart, or one whose mode quietly became something else,
/// looks exactly like an agent that made a strange decision.
/// </summary>
public sealed class AgentSettingsTests : IDisposable
{
    private static readonly Encoding Utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    private readonly string _path = Path.Combine(
        Path.GetTempPath(),
        $"rocket-agent-settings-{Guid.NewGuid():N}.ini");

    /// <summary>
    /// The file of SPEC §3, verbatim — the four categories, one per mode, and the two commands.
    /// </summary>
    private const string Complete = """
        [server]
        url     = https://workzone.chat/
        user_id = usr-me-77
        token   = tkn_S3cr3t_9f2aQx

        [watcher]
        poll_seconds = 60    ; как часто вотчер спрашивает rooms.get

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

    [Fact]
    public void EveryCategorySectionOfTheFileBecomesACategory()
    {
        var names = Written(Complete).Categories.Select(c => c.Name);

        Assert.Equal(new[] { "action", "question", "notice", "digest" }, names);
    }

    /// <summary>
    /// The description is read as it stands. SPEC §3 puts a <c>;</c> inside the description of
    /// <c>notice</c> itself, so treating the rest of the line as a comment — the rule that does
    /// hold for the <c>[watcher]</c> values — would hand the classifier half a sentence.
    /// </summary>
    [Fact]
    public void TheDescriptionIsReadWholeEvenWithASemicolonInIt()
    {
        var notice = Written(Complete).Categories.Single(c => c.Name == "notice");

        Assert.Equal("Мне надо просто знать, что это произошло; действий не требуется", notice.Description);
    }

    [Fact]
    public void TheModeComesOffTheSection()
    {
        var question = Written(Complete).Categories.Single(c => c.Name == "question");

        Assert.Equal(CategoryMode.Ask, question.Mode);
    }

    /// <summary>
    /// SPEC §3: four modes, and a fifth is a separate decision rather than an edit of the ini.
    /// </summary>
    [Fact]
    public void TheModesAreTheFourOfTheSpecAndNoMore()
    {
        Assert.Equal(
            new[] { CategoryMode.Execute, CategoryMode.Ask, CategoryMode.Notify, CategoryMode.Digest },
            Enum.GetValues<CategoryMode>());
    }

    /// <summary>
    /// A mode nobody implements must not fall back to anything. Defaulting it to <c>notify</c>
    /// would leave a category that silently does nothing, and defaulting it to <c>execute</c>
    /// would let an unreviewed word in a config file start the one step that acts outward.
    /// </summary>
    [Fact]
    public void AnUnknownModeIsRefusedRatherThanQuietlyDefaulted()
    {
        var error = Assert.Throws<CacheUnavailableException>(() => Written(WithCategory("escalate")));

        Assert.Contains("escalate", error.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// The description is what the classifier tells the categories apart by (SPEC §10), so a
    /// category without one cannot be chosen on any grounds and is not a category at all.
    /// </summary>
    [Fact]
    public void ACategoryWithoutADescriptionIsRefused()
    {
        var error = Assert.Throws<CacheUnavailableException>(() => Written("""
            [agent]
            classifier = claude -p --output-format json
            executor   = claude -p

            [category.action]
            mode = execute
            """));

        Assert.Contains("action", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TheClassifierCommandComesFromTheAgentSection()
    {
        Assert.Equal("claude -p --output-format json", Written(Complete).Classifier);
    }

    [Fact]
    public void TheExecutorCommandComesFromTheAgentSection()
    {
        Assert.Equal("claude -p", Written(Complete).Executor);
    }

    /// <summary>
    /// SPEC §3 — <c>executor_args</c> is optional, and its value is the argument text as written.
    /// Trimmed because the ini is written by hand and a value padded with spaces is the same
    /// value; absent means empty, which is the behaviour that existed before the key did.
    /// </summary>
    [Fact]
    public void ACategoryGrantsTheExecutorNothingUnlessItSaysSo()
    {
        Assert.All(
            Written(Complete).Categories,
            category => Assert.Equal(string.Empty, category.ExecutorArgs));
    }

    [Fact]
    public void TheGrantOfACategoryIsReadAsWrittenAndTrimmed()
    {
        var settings = Written("""
            [agent]
            classifier = claude -p --output-format json
            executor   = claude -p

            [category.action]
            description = Нужно что-то сделать прямо сейчас
            mode          = execute
            executor_args =   --allowedTools "Bash(glab:*) Read"
            """);

        Assert.Equal(
            """--allowedTools "Bash(glab:*) Read" """.TrimEnd(),
            settings.Categories.Single().ExecutorArgs);
    }

    /// <summary>
    /// SPEC §3 — <c>working_dir</c> is where both steps of §10 are started, and the user's home
    /// folder when the file says nothing. Inherited from the watcher was what it used to be, and
    /// that meant a build output folder when started by hand and <c>system32</c> under a
    /// Scheduled Task (docs/bugs/05).
    /// </summary>
    [Fact]
    public void TheAgentRunsInTheHomeFolderUnlessTheFileSaysOtherwise()
    {
        Assert.Equal(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            Written(Complete).WorkingDirectory);
    }

    [Fact]
    public void AWorkingDirectoryFromTheFileIsUsed()
    {
        var settings = Written(Complete.Replace(
            "executor   = claude -p",
            $"executor   = claude -p\nworking_dir = {Path.GetTempPath().TrimEnd(Path.DirectorySeparatorChar)}",
            StringComparison.Ordinal));

        Assert.Equal(Path.GetTempPath().TrimEnd(Path.DirectorySeparatorChar), settings.WorkingDirectory);
    }

    /// <summary>
    /// Environment variables are expanded, so the file can say <c>%USERPROFILE%</c> and stay
    /// readable by the person who wrote it.
    /// </summary>
    [Fact]
    public void AWorkingDirectoryMayBeWrittenWithEnvironmentVariables()
    {
        var settings = Written(Complete.Replace(
            "executor   = claude -p",
            "executor   = claude -p\nworking_dir = %USERPROFILE%",
            StringComparison.Ordinal));

        Assert.Equal(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            settings.WorkingDirectory);
    }

    /// <summary>
    /// A path that is not there is a refusal, not a quiet fall back to home: the agent would then
    /// run somewhere the file does not mention, which is the failure the key exists to end.
    /// </summary>
    [Fact]
    public void AWorkingDirectoryThatDoesNotExistIsRefused()
    {
        var error = Assert.Throws<CacheUnavailableException>(() => Written(Complete.Replace(
            "executor   = claude -p",
            @"executor   = claude -p
working_dir = Z:\no\such\place",
            StringComparison.Ordinal)));

        Assert.Contains("working_dir", error.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// docs/bugs/22: with no key in the file, <c>execute</c> and <c>ask</c> are not carried out.
    /// The default is the request the key comes from — an agent acting on a message out of a
    /// chat is switched on deliberately — and it is pinned here because a default that lives
    /// only in a property is a default nobody reads.
    /// </summary>
    [Fact]
    public void WithoutTheKeyOnlyTheTwoHarmlessModesAreCarriedOut()
    {
        var settings = Written(Complete);

        Assert.Equal([CategoryMode.Digest, CategoryMode.Notify], settings.AutoModes);
    }

    /// <summary>A comma-separated list, the way the other list-shaped keys of SPEC §3 are.</summary>
    [Fact]
    public void TheModesAreReadAsAList()
    {
        var settings = Written(WithModes("digest, notify, execute"));

        Assert.Equal(
            [CategoryMode.Digest, CategoryMode.Notify, CategoryMode.Execute],
            settings.AutoModes);
    }

    /// <summary>
    /// A key written with nothing after it means none, and that is a state to be able to ask
    /// for: the classifier still names every category, and the person reads the verdicts before
    /// letting anything act on them.
    /// </summary>
    [Fact]
    public void AnEmptyValueMeansNothingIsCarriedOut()
    {
        Assert.Empty(Written(WithModes(string.Empty)).AutoModes);
    }

    /// <summary>
    /// An unknown word is a refusal, exactly as it is in a category's own <c>mode</c>. This key
    /// decides whether the step that acts outward is reached at all, so a typo quietly dropping
    /// <c>execute</c> — or quietly leaving it in — is the mistake that shows up far from the
    /// file that caused it (SPEC §3, §10).
    /// </summary>
    [Fact]
    public void AnUnknownModeInTheListIsRefused()
    {
        var error = Assert.Throws<CacheUnavailableException>(() => Written(WithModes("digest, run")));

        Assert.Contains("auto_modes", error.Message, StringComparison.Ordinal);
        Assert.Contains("run", error.Message, StringComparison.Ordinal);
    }

    private static string WithModes(string list) => Complete.Replace(
        "executor   = claude -p",
        $"executor   = claude -p\nauto_modes = {list}",
        StringComparison.Ordinal);

    private static string WithCategory(string mode) => $"""
        [agent]
        classifier = claude -p --output-format json
        executor   = claude -p

        [category.incident]
        description = Что-то сломалось и это надо чинить
        mode        = {mode}
        """;

    private AgentSettings Written(string text)
    {
        File.WriteAllText(_path, text, Utf8);
        return AgentSettings.Read(_path);
    }
}
