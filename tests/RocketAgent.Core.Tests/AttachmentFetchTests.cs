using System.Net;
using RocketAgent.Core.Tests.Fakes;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §8, second half, and <c>get_file</c> of SPEC §11: the path to the local file, and a
/// download first when there is none. The row is the only claim that a file is there —
/// «Файл на диске без записи в БД считается отсутствующим и перекачивается» — and it is
/// written after the bytes land, never before.
/// </summary>
public sealed class AttachmentFetchTests
{
    private const string FileId = "f-7788";

    private const string FileName = "report.pdf";

    /// <summary>
    /// SPEC §11: <c>get_file(file_id)</c> hands over the path to the local file, downloading it
    /// when there is none. The path it returns is a path to bytes that are actually on disk.
    /// </summary>
    [Fact]
    public async Task GetFileDownloadsTheAttachmentItDoesNotHaveYet()
    {
        using var world = new AttachmentWorld();
        world.Registered(FileId, FileName);

        var path = await world.Operations.GetFileAsync(FileId);

        Assert.True(File.Exists(path));
    }

    /// <summary>And the path is the one SPEC §2 composes, not a temporary one of its own.</summary>
    [Fact]
    public async Task PathHandedOverIsCacheFilesFileIdName()
    {
        using var world = new AttachmentWorld();
        world.Registered(FileId, FileName);

        var path = await world.Operations.GetFileAsync(FileId);

        Assert.Equal(world.PathOf(FileId, FileName), path);
    }

    /// <summary>
    /// The second call in the same turn asks the server for nothing: the file is local, and the
    /// row says so. An agent reading a thread of ten attachments would otherwise pay for the
    /// same file on every mention of it.
    /// </summary>
    [Fact]
    public async Task SecondGetFileForTheSameIdAsksTheServerForNothing()
    {
        using var world = new AttachmentWorld();
        world.Registered(FileId, FileName);

        await world.Operations.GetFileAsync(FileId);
        await world.Operations.GetFileAsync(FileId);

        Assert.Single(world.FileRequests());
    }

    /// <summary>
    /// SPEC §11: a refusal is a refusal in words. An empty path would read as «there is no such
    /// attachment» and as «it is not downloaded yet» at the same time, and the agent would spend
    /// a turn on the wrong one of the two.
    /// </summary>
    [Fact]
    public async Task GetFileOnAnUnregisteredIdRefusesInsteadOfHandingBackAnEmptyPath()
    {
        using var world = new AttachmentWorld();

        var refusal = await Assert.ThrowsAsync<InvalidOperationException>(
            () => world.Operations.GetFileAsync("f-nobody-registered"));

        Assert.Contains("f-nobody-registered", refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// SPEC §8: «<c>local_path</c> и <c>downloaded_at</c> заполняются после успешной записи на
    /// диск» — so the column, when it is filled, names a file that exists.
    /// </summary>
    [Fact]
    public async Task LocalPathNamesAFileThatIsOnDisk()
    {
        using var world = new AttachmentWorld();
        world.Registered(FileId, FileName);

        await world.Operations.GetFileAsync(FileId);

        Assert.True(File.Exists(world.Files.Find(FileId)!.LocalPath));
    }

    /// <summary>And <c>downloaded_at</c> is the moment of that write (SPEC §4, §8).</summary>
    [Fact]
    public async Task DownloadedAtIsTheInstantOfTheSuccessfulWrite()
    {
        using var world = new AttachmentWorld();
        world.Registered(FileId, FileName);

        await world.Operations.GetFileAsync(FileId);

        Assert.Equal(TestWorld.Now, world.Files.Find(FileId)!.DownloadedAt);
    }

    /// <summary>
    /// SPEC §8: «Файл на диске без записи в БД считается отсутствующим и перекачивается». Bytes
    /// nobody recorded could be anything — a half-written download of a previous run, or a file
    /// of the same name from before a rename — and trusting them would hand the agent content we
    /// never checked.
    /// </summary>
    [Fact]
    public async Task FileOnDiskWithoutARowCountsAsAbsentAndIsFetchedAgain()
    {
        using var world = new AttachmentWorld();
        world.PutOnDisk(FileId, FileName, "остаток прошлого запуска");
        world.Registered(FileId, FileName);

        await world.Operations.GetFileAsync(FileId);

        Assert.Single(world.FileRequests());
    }

    /// <summary>And what is on disk afterwards is the freshly downloaded copy, not the leftover.</summary>
    [Fact]
    public async Task RefetchedFileReplacesTheBytesNobodyRecorded()
    {
        using var world = new AttachmentWorld();
        world.PutOnDisk(FileId, FileName, "остаток прошлого запуска");
        world.Registered(FileId, FileName);
        world.Fake.FileContent = _ => "свежая копия";

        var path = await world.Operations.GetFileAsync(FileId);

        Assert.Equal("свежая копия", await File.ReadAllTextAsync(path));
    }

    /// <summary>
    /// A refused download leaves nothing behind: not the file, not half of it, not the folder
    /// standing in for it. Anything left there would be counted as a file on disk by the next
    /// run — and SPEC §8 answers that case with «перекачивается», which only works if the
    /// bytes are honestly absent.
    /// </summary>
    [Fact]
    public async Task FailedDownloadLeavesNoFileOnDisk()
    {
        using var world = new AttachmentWorld();
        world.Registered(FileId, FileName);
        world.Fake.Failure = _ => FakeReply.Error(HttpStatusCode.Forbidden);

        await Assert.ThrowsAsync<RocketRequestFailed>(() => world.Operations.GetFileAsync(FileId));

        Assert.False(File.Exists(world.PathOf(FileId, FileName)));
    }

    /// <summary>
    /// And no <c>local_path</c> in the table either (SPEC §8): the column is written after a
    /// successful write to disk, and a failed download had none.
    /// </summary>
    [Fact]
    public async Task FailedDownloadLeavesLocalPathEmpty()
    {
        using var world = new AttachmentWorld();
        world.Registered(FileId, FileName);
        world.Fake.Failure = _ => FakeReply.Error(HttpStatusCode.Forbidden);

        await Assert.ThrowsAsync<RocketRequestFailed>(() => world.Operations.GetFileAsync(FileId));

        Assert.Null(world.Files.Find(FileId)!.LocalPath);
    }
}
