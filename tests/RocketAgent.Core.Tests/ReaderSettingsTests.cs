using RocketAgent.Reader;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §3 — <c>settings.ini</c>. Parsing a config is where a silent mistake lives longest: a
/// value that quietly falls back to a default looks exactly like a working client, and the
/// mistake surfaces months later as "why did it only read three seconds back".
/// </summary>
public sealed class ReaderSettingsTests : IDisposable
{
    private readonly string _path = Path.Combine(
        Path.GetTempPath(),
        $"rocket-settings-{Guid.NewGuid():N}.ini");

    private const string Complete = """
        [server]
        url     = https://workzone.chat/
        user_id = usr-me-77
        token   = tkn_S3cr3t_9f2aQx

        [watcher]
        freshness_seconds = 7     ; дедупликация
        deletes_minutes   = 30
        output_max_chars  = 12000
        message_max_chars = 2500
        """;

    public void Dispose() => File.Delete(_path);

    [Fact]
    public void BothSectionsAreRead()
    {
        var settings = Written(Complete);

        Assert.Equal("usr-me-77", settings.Credentials.UserId);
        Assert.Equal(7, settings.Watcher.FreshnessSeconds);
    }

    /// <summary>The trailing `; comment` of SPEC §3 is not part of the value.</summary>
    [Fact]
    public void ATrailingCommentIsNotPartOfTheValue()
    {
        Assert.Equal(7, Written(Complete).Watcher.FreshnessSeconds);
    }

    [Fact]
    public void EveryWatcherKeyTheReaderUsesComesOffTheFile()
    {
        var settings = Written(Complete);

        Assert.Equal(30, settings.Watcher.DeletesMinutes);
        Assert.Equal(12_000, settings.Watcher.OutputMaxChars);
        Assert.Equal(2_500, settings.Watcher.MessageMaxChars);
    }

    /// <summary>An absent optional key falls back to the default of SPEC §3, not to zero.</summary>
    [Fact]
    public void AnAbsentWatcherKeyFallsBackToTheSpecDefault()
    {
        var settings = Written("""
            [server]
            url = https://workzone.chat/
            user_id = usr-me-77
            token = tkn
            """);

        Assert.Equal(new WatcherSettings().OutputMaxChars, settings.Watcher.OutputMaxChars);
    }

    [Fact]
    public void AMissingFileIsRefusedWithAReadableLine()
    {
        var error = Assert.Throws<CacheUnavailableException>(() => ReaderSettings.Read(_path));

        Assert.Contains("settings", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// A required key must never fall back silently: without a token the client would go on and
    /// fail later, somewhere that says nothing about the config.
    /// </summary>
    [Fact]
    public void AMissingRequiredKeyIsRefusedRatherThanDefaulted()
    {
        var error = Assert.Throws<CacheUnavailableException>(() => Written("""
            [server]
            url = https://workzone.chat/
            user_id = usr-me-77
            """));

        Assert.Contains("token", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AnEmptyRequiredValueCountsAsMissing()
    {
        Assert.Throws<CacheUnavailableException>(() => Written("""
            [server]
            url = https://workzone.chat/
            user_id = usr-me-77
            token =
            """));
    }

    [Fact]
    public void AnUnusableUrlIsRefusedInsteadOfThrowingOutOfTheProcess()
    {
        var error = Assert.Throws<CacheUnavailableException>(() => Written("""
            [server]
            url = не ссылка
            user_id = usr-me-77
            token = tkn
            """));

        Assert.Contains("url", error.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// The file is shared with the watcher (SPEC §3), so a key that belongs to the other binary
    /// must not break the reader's parse.
    /// </summary>
    [Fact]
    public void AKeyThatBelongsToTheWatcherDoesNotBreakTheParse()
    {
        var settings = Written("""
            [server]
            url = https://workzone.chat/
            user_id = usr-me-77
            token = tkn

            [watcher]
            poll_seconds = 60
            backfill_pages = 1
            digest_hours = 24
            output_max_chars = 999

            [category.action]
            description = Нужно что-то сделать прямо сейчас
            mode = execute
            """);

        Assert.Equal(999, settings.Watcher.OutputMaxChars);
    }

    private ReaderSettings Written(string text)
    {
        File.WriteAllText(_path, text, CliSurface.OutputEncoding);
        return ReaderSettings.Read(_path);
    }
}
