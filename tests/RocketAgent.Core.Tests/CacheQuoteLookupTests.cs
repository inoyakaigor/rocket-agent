using RocketAgent.Core.Tests.Fakes;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §7, step 2 — a link into a room we cannot read is answered from the quote that carried
/// it into a room we can. The lookup scans <c>raw</c> for <c>attachments[].message_link</c>,
/// and this is the production path behind it: the rest of the tranche exercises the in-memory
/// store, so without these the SQLite implementation of that step is unverified.
/// </summary>
[Collection(SqliteTests.Name)]
public sealed class CacheQuoteLookupTests
{
    private const string LinkedId = "mrcEQZjQMydBNwu8Y";

    private static string Quoting(string linkedId) =>
        $$"""
        {"_id":"m-quote","msg":"смотри выше","attachments":[
          {"message_link":"https://workzone.chat/channel/ENV_STAGING?msg={{linkedId}}",
           "author_name":"m.kolotkov","text":"@CRM виджет не отображается"}]}
        """;

    [Fact]
    public void TheMessageQuotingTheLinkIsFound()
    {
        using var temp = new TempCacheFile();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);
        cache.Messages.Upsert(CacheRows.Message("m-quote", raw: Quoting(LinkedId)));

        var found = cache.Messages.FindQuoting(LinkedId);

        Assert.Equal("m-quote", found?.Id);
    }

    [Fact]
    public void AMessageQuotingSomethingElseIsNotMistakenForIt()
    {
        using var temp = new TempCacheFile();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);
        cache.Messages.Upsert(CacheRows.Message("m-quote", raw: Quoting("someOtherIdXXXXXX")));

        Assert.Null(cache.Messages.FindQuoting(LinkedId));
    }

    [Fact]
    public void AMessageWithNoAttachmentsAtAllIsNotAQuote()
    {
        using var temp = new TempCacheFile();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);
        cache.Messages.Upsert(CacheRows.Message("m-plain"));

        Assert.Null(cache.Messages.FindQuoting(LinkedId));
    }

    /// <summary>
    /// One unparseable <c>raw</c> must not take the whole lookup down with it: SQLite's
    /// <c>json_type</c> raises on a non-JSON string, so a single bad row would otherwise make
    /// every link in the cache unresolvable rather than just that one.
    /// </summary>
    [Fact]
    public void ARowWhoseRawIsNotJsonDoesNotBreakTheLookup()
    {
        using var temp = new TempCacheFile();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);
        cache.Messages.Upsert(CacheRows.Message("m-broken", raw: "not json at all " + LinkedId));
        cache.Messages.Upsert(CacheRows.Message("m-quote", raw: Quoting(LinkedId)));

        var found = cache.Messages.FindQuoting(LinkedId);

        Assert.Equal("m-quote", found?.Id);
    }

    /// <summary>The id goes into the query as data, so its wildcards stay literal (SPEC §4).</summary>
    [Fact]
    public void WildcardsInTheSearchedIdAreTreatedAsLiterals()
    {
        using var temp = new TempCacheFile();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);
        cache.Messages.Upsert(CacheRows.Message("m-quote", raw: Quoting(LinkedId)));

        Assert.Null(cache.Messages.FindQuoting("mrcEQZjQMydBNwu8_"));
    }
}
