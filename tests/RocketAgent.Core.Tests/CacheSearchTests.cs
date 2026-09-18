using RocketAgent.Core.Tests.Fakes;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §4 — search over the cache is case-insensitive for Cyrillic, and it is .NET that folds
/// the case. SQLite's own <c>LIKE</c> and <c>lower()</c> equate "CRM" with "crm" but not
/// "Отчёт" with "отчёт", and for correspondence that is almost entirely in Russian that would
/// be a search working every other time and looking like a random bug.
/// </summary>
[Collection(SqliteTests.Name)]
public sealed class CacheSearchTests
{
    /// <summary>The rule in its plainest form: "Отчёт" is found by "отчёт" (SPEC §4).</summary>
    [Fact]
    public void LowercaseCyrillicQueryFindsAMessageWrittenInUppercase()
    {
        using var temp = new TempCacheFile();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);
        cache.Messages.Upsert(CacheRows.Message("m-1", text: "Отчёт за июль готов"));

        var found = cache.Messages.Search("отчёт", roomId: null, author: null, mentions: null, limit: 10);

        Assert.Single(found);
    }

    [Fact]
    public void UppercaseCyrillicQueryFindsAMessageWrittenInLowercase()
    {
        using var temp = new TempCacheFile();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);
        cache.Messages.Upsert(CacheRows.Message("m-1", text: "отчёт за июль готов"));

        var found = cache.Messages.Search("ОТЧЁТ", roomId: null, author: null, mentions: null, limit: 10);

        Assert.Single(found);
    }

    /// <summary>ASCII must not regress while Cyrillic is being fixed (SPEC §4).</summary>
    [Fact]
    public void LowercaseLatinQueryFindsAMessageWrittenInUppercase()
    {
        using var temp = new TempCacheFile();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);
        cache.Messages.Upsert(CacheRows.Message("m-1", text: "CRM-2545 готово"));

        var found = cache.Messages.Search("crm-2545", roomId: null, author: null, mentions: null, limit: 10);

        Assert.Single(found);
    }

    [Fact]
    public void SearchMatchesInsideTheTextAndNotOnlyAtItsStart()
    {
        using var temp = new TempCacheFile();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);
        cache.Messages.Upsert(CacheRows.Message("m-1", text: "к вечеру пришлю Отчёт по релизу"));

        var found = cache.Messages.Search("отчёт", roomId: null, author: null, mentions: null, limit: 10);

        Assert.Single(found);
    }

    [Fact]
    public void SearchSkipsMessagesThatDoNotContainTheQuery()
    {
        using var temp = new TempCacheFile();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);
        cache.Messages.Upsert(CacheRows.Message("m-1", text: "деплой прошёл"));

        var found = cache.Messages.Search("отчёт", roomId: null, author: null, mentions: null, limit: 10);

        Assert.Empty(found);
    }

    /// <summary>SPEC §11: <c>search_messages(query, room?, limit)</c> can be narrowed to one room.</summary>
    [Fact]
    public void SearchNarrowedToARoomIgnoresOtherRooms()
    {
        using var temp = new TempCacheFile();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);
        cache.Messages.Upsert(CacheRows.Message("m-1", roomId: "room-a", text: "Отчёт"));
        cache.Messages.Upsert(CacheRows.Message("m-2", roomId: "room-b", text: "Отчёт"));

        var found = cache.Messages.Search("отчёт", roomId: "room-a", author: null, mentions: null, limit: 10);

        Assert.Equal(new[] { "m-1" }, found.Select(m => m.Id).ToArray());
    }

    [Fact]
    public void SearchStopsAtTheLimit()
    {
        using var temp = new TempCacheFile();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);
        for (var i = 0; i < 5; i++)
        {
            cache.Messages.Upsert(CacheRows.Message($"m-{i}", ts: CacheRows.Ts.AddMinutes(i), text: "Отчёт"));
        }

        var found = cache.Messages.Search("отчёт", roomId: null, author: null, mentions: null, limit: 2);

        Assert.Equal(2, found.Count);
    }

    /// <summary>
    /// docs/bugs/20 — an author with no query at all is a complete question: «последние N
    /// сообщений этого человека». It is how a person asks about his own messages, and the only
    /// way: mentions_me marks what was addressed to him, so his own rows are never marked
    /// (SPEC §9).
    /// </summary>
    [Fact]
    public void AnAuthorWithNoQueryAnswersThatPersonsMessages()
    {
        using var temp = new TempCacheFile();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);
        cache.Messages.Upsert(CacheRows.Message("m-1", text: "готово", author: "i.zviagintsev"));
        cache.Messages.Upsert(CacheRows.Message("m-2", text: "принято", author: "o.popov"));

        var found = cache.Messages.Search(query: null, roomId: null, author: "i.zviagintsev", mentions: null, limit: 10);

        Assert.Equal(["m-1"], found.Select(message => message.Id));
    }

    /// <summary>
    /// The username is matched whole and not as a substring: a bot account named after a person
    /// would otherwise answer every question about that person.
    /// </summary>
    [Fact]
    public void TheAuthorFilterMatchesTheWholeUsername()
    {
        using var temp = new TempCacheFile();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);
        cache.Messages.Upsert(CacheRows.Message("m-1", text: "готово", author: "i.zviagintsev.bot"));

        var found = cache.Messages.Search(query: null, roomId: null, author: "i.zviagintsev", mentions: null, limit: 10);

        Assert.Empty(found);
    }

    /// <summary>Folded on both sides, like every other comparison over this table (SPEC §4).</summary>
    [Fact]
    public void TheAuthorFilterFoldsCase()
    {
        using var temp = new TempCacheFile();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);
        cache.Messages.Upsert(CacheRows.Message("m-1", text: "готово", author: "I.Zviagintsev"));

        var found = cache.Messages.Search(query: null, roomId: null, author: "i.zviagintsev", mentions: null, limit: 10);

        Assert.Single(found);
    }

    /// <summary>Both filters narrow together, the way room and query already do.</summary>
    [Fact]
    public void AuthorAndQueryNarrowTogether()
    {
        using var temp = new TempCacheFile();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);
        cache.Messages.Upsert(CacheRows.Message("m-1", text: "Отчёт за июль", author: "i.zviagintsev"));
        cache.Messages.Upsert(CacheRows.Message("m-2", text: "Отчёт за июль", author: "o.popov"));
        cache.Messages.Upsert(CacheRows.Message("m-3", text: "готово", author: "i.zviagintsev"));

        var found = cache.Messages.Search("отчёт", roomId: null, author: "i.zviagintsev", mentions: null, limit: 10);

        Assert.Equal(["m-1"], found.Select(message => message.Id));
    }

    /// <summary>
    /// docs/bugs/21 — the mark alone is a question: «упоминали ли меня здесь». The case that
    /// proved it was a mention of a team the user belongs to, where the text holds no name at
    /// all, so a search by username answers "нет" about a message that does concern him.
    /// </summary>
    [Fact]
    public void TheMentionsMarkAloneAnswersWhoWasAddressed()
    {
        using var temp = new TempCacheFile();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);
        cache.Messages.Upsert(CacheRows.Message("m-1", text: "INC-16563 - [P2/CRM] … @CRM", mentionsMe: MentionsMeState.Personal));
        cache.Messages.Upsert(CacheRows.Message("m-2", text: "инцидент починили"));

        var found = cache.Messages.Search(
            query: null, roomId: null, author: null, mentions: [MentionsMeState.Personal], limit: 10);

        Assert.Equal(["m-1"], found.Select(message => message.Id));
    }

    /// <summary>
    /// The three states are told apart, not lumped into "marked somehow": @all and @here concern
    /// the user without being addressed to him, which is the whole reason the column is not a
    /// flag (SPEC §9).
    /// </summary>
    [Fact]
    public void EveryoneAndPersonalAreDifferentAnswers()
    {
        using var temp = new TempCacheFile();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);
        cache.Messages.Upsert(CacheRows.Message("m-1", text: "@CRM гляньте", mentionsMe: MentionsMeState.Personal));
        cache.Messages.Upsert(CacheRows.Message("m-2", text: "@here релиз", mentionsMe: MentionsMeState.Everyone));

        var found = cache.Messages.Search(
            query: null, roomId: null, author: null, mentions: [MentionsMeState.Everyone], limit: 10);

        Assert.Equal(["m-2"], found.Select(message => message.Id));
    }

    /// <summary>All filters narrow together, the way room, query and author already do.</summary>
    [Fact]
    public void TheMentionsMarkNarrowsTogetherWithTheQuery()
    {
        using var temp = new TempCacheFile();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);
        cache.Messages.Upsert(CacheRows.Message("m-1", text: "Отчёт за июль @CRM", mentionsMe: MentionsMeState.Personal));
        cache.Messages.Upsert(CacheRows.Message("m-2", text: "Отчёт за июль"));
        cache.Messages.Upsert(CacheRows.Message("m-3", text: "инцидент @CRM", mentionsMe: MentionsMeState.Personal));

        var found = cache.Messages.Search(
            "отчёт", roomId: null, author: null, mentions: [MentionsMeState.Personal], limit: 10);

        Assert.Equal(["m-1"], found.Select(message => message.Id));
    }

    /// <summary>
    /// <c>any</c> is «помечено хоть как-нибудь» — the question «что тут меня вообще касалось»,
    /// which includes the announcements to the whole channel. One call and one answer: asking it
    /// as two would leave the caller merging two lists and two ceilings by hand.
    /// </summary>
    [Fact]
    public void AnyTakesBothMarksAndLeavesTheRest()
    {
        using var temp = new TempCacheFile();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);
        cache.Messages.Upsert(CacheRows.Message("m-1", ts: CacheRows.Ts, text: "@CRM гляньте", mentionsMe: MentionsMeState.Personal));
        cache.Messages.Upsert(CacheRows.Message("m-2", ts: CacheRows.Ts.AddMinutes(1), text: "@here релиз", mentionsMe: MentionsMeState.Everyone));
        cache.Messages.Upsert(CacheRows.Message("m-3", ts: CacheRows.Ts.AddMinutes(2), text: "чужая переписка"));

        MentionsMeStates.TryParseFilter("any", out var any);
        var found = cache.Messages.Search(query: null, roomId: null, author: null, mentions: any, limit: 10);

        Assert.Equal(["m-1", "m-2"], found.Select(message => message.Id));
    }

    /// <summary>
    /// And it is a filter word, not a state: nothing may write <c>any</c> into the column, so it
    /// has no place in <see cref="MentionsMeState"/> and none in a rendered answer.
    /// </summary>
    [Fact]
    public void AnyIsAFilterWordAndNotAColumnValue()
    {
        Assert.False(MentionsMeStates.TryParse("any", out _));
    }

    /// <summary>
    /// The folding lives in .NET and is testable on its own, which is the point of registering
    /// it through <c>CreateFunction</c> instead of leaning on SQLite (SPEC §4).
    /// </summary>
    [Fact]
    public void FoldingLowersCyrillic()
    {
        Assert.Equal("отчёт", CacheFunctions.Fold("Отчёт"));
    }

    [Fact]
    public void FoldingLowersLatin()
    {
        Assert.Equal("crm", CacheFunctions.Fold("CRM"));
    }

    [Fact]
    public void FoldingPassesNullThrough()
    {
        Assert.Null(CacheFunctions.Fold(null));
    }

    /// <summary>
    /// The function is reachable from SQL under its declared name — a search that folded only
    /// in C# would have to pull every row into memory first (SPEC §4).
    /// </summary>
    [Fact]
    public void FoldingFunctionIsCallableFromSql()
    {
        using var temp = new TempCacheFile();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);

        using var command = cache.Connection.CreateCommand();
        command.CommandText = $"SELECT {CacheFunctions.FoldName}('Отчёт')";

        Assert.Equal("отчёт", command.ExecuteScalar() as string);
    }
}
