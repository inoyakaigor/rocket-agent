namespace RocketAgent.Core.Tests.Fakes;

/// <summary>
/// The one xUnit collection every test that opens a real database file belongs to, so that no
/// two of them run at the same time.
///
/// Not a performance choice — a correctness one. <see cref="TempCacheFile.Dispose"/> has to call
/// <c>SqliteConnection.ClearAllPools()</c>, because a pooled connection keeps the file handle
/// open and Windows will not delete a folder underneath one. But that call is global: it drops
/// the pooled connections of every other test running at that moment, and xUnit runs test
/// classes in parallel by default. The result was a failure that appeared perhaps one run in
/// ten, in whichever class happened to be mid-query, and never in the class that caused it.
/// </summary>
[CollectionDefinition(Name)]
public sealed class SqliteTests
{
    public const string Name = "sqlite";
}
