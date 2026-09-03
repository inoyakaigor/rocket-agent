using RocketAgent.Core.Tests.Fakes;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §4, §6 — what an upsert from the delta writes and what it deliberately leaves alone.
/// The columns an edit rewrites are named in SPEC §6: <c>text</c>, <c>updated_at</c>,
/// <c>raw</c>, <c>mentions_me</c>. <c>ts</c> is not among them, and that is what keeps
/// sorting and coverage from drifting.
/// </summary>
[Collection(SqliteTests.Name)]
public sealed class CacheMessageWriteTests
{
    private const string Id = "msg-edited";

    [Fact]
    public void EditRewritesTheText()
    {
        using var temp = new TempCacheFile();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);
        cache.Messages.Upsert(CacheRows.Message(Id, text: "Отчёт за июль готов"));

        cache.Messages.Upsert(CacheRows.Message(Id, text: "Отчёт за июль готов, правка"));

        Assert.Equal("Отчёт за июль готов, правка", cache.Messages.Find(Id)!.Text);
    }

    [Fact]
    public void EditRewritesUpdatedAt()
    {
        using var temp = new TempCacheFile();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);
        var edited = CacheRows.Ts.AddSeconds(29);
        cache.Messages.Upsert(CacheRows.Message(Id));

        cache.Messages.Upsert(CacheRows.Message(Id, updatedAt: edited));

        Assert.Equal(edited, cache.Messages.Find(Id)!.UpdatedAt);
    }

    [Fact]
    public void EditRewritesRaw()
    {
        using var temp = new TempCacheFile();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);
        const string editedRaw = """{"_id":"msg-edited","msg":"правка","editedAt":"2026-08-15T16:08:41.000Z"}""";
        cache.Messages.Upsert(CacheRows.Message(Id));

        cache.Messages.Upsert(CacheRows.Message(Id, raw: editedRaw));

        Assert.Equal(editedRaw, cache.Messages.Find(Id)!.Raw);
    }

    [Fact]
    public void EditRewritesMentionsMe()
    {
        using var temp = new TempCacheFile();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);
        cache.Messages.Upsert(CacheRows.Message(Id, mentionsMe: MentionsMeState.None));

        cache.Messages.Upsert(CacheRows.Message(Id, mentionsMe: MentionsMeState.Personal));

        Assert.Equal(MentionsMeState.Personal, cache.Messages.Find(Id)!.MentionsMe);
    }

    /// <summary>
    /// <c>ts</c> is outside the update list of SPEC §6, so it survives even an upsert that
    /// carries another value — which is what a test of "an edit does not move ts" has to
    /// check, since a fixture repeating the same <c>ts</c> would pass against anything.
    /// </summary>
    [Fact]
    public void EditLeavesTsWhereTheFirstWritePutIt()
    {
        using var temp = new TempCacheFile();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);
        cache.Messages.Upsert(CacheRows.Message(Id, ts: CacheRows.Ts));

        cache.Messages.Upsert(CacheRows.Message(Id, ts: CacheRows.Ts.AddHours(3)));

        Assert.Equal(CacheRows.Ts, cache.Messages.Find(Id)!.Ts);
    }

    [Fact]
    public void EditReplacesTheRowInsteadOfAddingASecondOne()
    {
        using var temp = new TempCacheFile();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);
        cache.Messages.Upsert(CacheRows.Message(Id));

        cache.Messages.Upsert(CacheRows.Message(Id, text: "правка"));

        Assert.Equal("1", temp.Scalar($"SELECT COUNT(*) FROM messages WHERE id = '{Id}'"));
    }

    /// <summary>
    /// The flag exists because the server never hands back the text of a deleted message, in
    /// any mode: if the row is not kept, there is nothing left to read it from (SPEC §4, §6).
    /// </summary>
    [Fact]
    public void DeletionSetsTheDeletedFlag()
    {
        using var temp = new TempCacheFile();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);
        cache.Messages.Upsert(CacheRows.Message(Id));

        cache.Messages.MarkDeleted(Id);

        Assert.True(cache.Messages.Find(Id)!.Deleted);
    }

    [Fact]
    public void DeletionKeepsTheTextOfTheMessage()
    {
        using var temp = new TempCacheFile();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);
        cache.Messages.Upsert(CacheRows.Message(Id, text: "Отчёт за июль готов"));

        cache.Messages.MarkDeleted(Id);

        Assert.Equal("Отчёт за июль готов", cache.Messages.Find(Id)!.Text);
    }

    [Fact]
    public void DeletionKeepsTheRow()
    {
        using var temp = new TempCacheFile();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);
        cache.Messages.Upsert(CacheRows.Message(Id));

        cache.Messages.MarkDeleted(Id);

        Assert.Equal("1", temp.Scalar($"SELECT COUNT(*) FROM messages WHERE id = '{Id}'"));
    }

    /// <summary>
    /// <c>deleted[]</c> carries only <c>{ _id, _deletedAt }</c>, so a message that never
    /// reached the cache has no text to build a row from and the reference is dropped (SPEC §6).
    /// </summary>
    [Fact]
    public void DeletionOfAMessageAbsentFromTheCacheWritesNoRow()
    {
        using var temp = new TempCacheFile();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);

        cache.Messages.MarkDeleted("msg-never-seen");

        Assert.Equal("0", temp.Scalar("SELECT COUNT(*) FROM messages"));
    }

    [Fact]
    public void DeletionOfAMessageAbsentFromTheCacheIsNotAnError()
    {
        using var temp = new TempCacheFile();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);

        Assert.Null(Record.Exception(() => cache.Messages.MarkDeleted("msg-never-seen")));
    }

    /// <summary>
    /// Quotes, mentions and attachments are all read back out of <c>raw</c> later, so it is
    /// stored exactly as the server sent it — parsing is the reader's job (SPEC §4).
    /// </summary>
    [Fact]
    public void RawIsStoredVerbatim()
    {
        const string raw =
            """
            {"_id":"msg-quote","msg":"см. \"Отчёт\"","attachments":[{"message_link":"https://workzone.chat/group/CRM?msg=abc123","text":"цитата"}],"mentions":[{"name":"CRM","type":"team","_id":"66fd290720e97bbc2a5fba39"}]}
            """;
        using var temp = new TempCacheFile();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);

        cache.Messages.Upsert(CacheRows.Message("msg-quote", raw: raw));

        Assert.Equal(raw, temp.Scalar("SELECT raw FROM messages WHERE id = 'msg-quote'"));
    }

    /// <summary>A thread reply keeps its root id, which is what <c>get_thread</c> reads (SPEC §4).</summary>
    [Fact]
    public void ThreadReplyKeepsItsTmid()
    {
        using var temp = new TempCacheFile();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);

        cache.Messages.Upsert(CacheRows.Message("msg-reply", tmid: "root99"));

        Assert.Equal("root99", cache.Messages.Find("msg-reply")!.Tmid);
    }

    [Fact]
    public void RootMessageKeepsANullTmid()
    {
        using var temp = new TempCacheFile();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);

        cache.Messages.Upsert(CacheRows.Message("msg-root", tmid: null));

        Assert.Null(cache.Messages.Find("msg-root")!.Tmid);
    }
}
