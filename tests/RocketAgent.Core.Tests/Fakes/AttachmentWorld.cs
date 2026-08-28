using RocketAgent.Reader;

namespace RocketAgent.Core.Tests.Fakes;

/// <summary>
/// A <see cref="TestWorld"/> plus the attachment half of SPEC §8: the <c>files</c> table, the
/// component that fills it, and a data root of its own under <see cref="Path.GetTempPath"/>.
/// The root is created here and deleted here, so the real <c>%APPDATA%</c> is never involved —
/// which is also why it is not folded into <see cref="TestWorld"/>: a test that never asks for
/// a file must not leave a folder behind.
/// </summary>
internal sealed class AttachmentWorld : IDisposable
{
    private FileSync? _sync;
    private ReadOperations? _operations;

    public AttachmentWorld()
    {
        Root = Path.Combine(Path.GetTempPath(), "rocket-agent-tests", Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(Root);
    }

    public TestWorld World { get; } = new();

    /// <summary>Stands in for <c>%APPDATA%</c> — the root SPEC §2 composes every path from.</summary>
    public string Root { get; }

    public InMemoryFileStore Files { get; } = new();

    public FakeServer Fake => World.Fake;

    /// <summary>
    /// Cached like the services of <see cref="TestWorld"/>: a test about a second
    /// <c>get_file</c> in the same agent turn has to hold the same instance.
    /// </summary>
    public FileSync Sync => _sync ??= new FileSync(World.Server, Files, World.Clock, Root);

    /// <summary>The one core of SPEC §11, this time with the file operation on it.</summary>
    public ReadOperations Operations =>
        _operations ??= new ReadOperations(World.Rooms, World.Messages, World.Reader, World.Server, Sync);

    public McpSurface Surface => new(Operations, World.Settings);

    /// <summary>
    /// Where <c>cache\files\&lt;file_id&gt;\&lt;name&gt;</c> lands, spelled out rather than taken from
    /// <see cref="CachePaths"/>: a test that reads its expectation off the code under test
    /// cannot notice that code being wrong.
    /// </summary>
    public string PathOf(string fileId, string name) =>
        Path.Combine(Root, "Igor Zviagintsev", "Rocket Agent", "cache", "files", fileId, name);

    /// <summary>Every request that went for an attachment rather than for the API.</summary>
    public IReadOnlyList<RecordedRequest> FileRequests() => World.FileRequests();

    /// <summary>
    /// A message written into the cache with the given mark, then handed to the file half of
    /// SPEC §8 — the write path of the watcher, minus the parts other tranches own.
    /// </summary>
    public async Task<CachedMessage> WriteAsync(
        string messageJson,
        MentionsMeState mentionsMe = MentionsMeState.None)
    {
        var incoming = await World.IncomingAsync(messageJson);
        var row = CachedMessage.From(incoming) with { MentionsMe = mentionsMe };

        World.Messages.Upsert(row);
        await Sync.WriteAsync(row);
        return row;
    }

    /// <summary>
    /// An attachment already registered and not yet downloaded — the state the lazy half of
    /// SPEC §8 starts from, put in place without going through the write path so a test about
    /// <c>get_file</c> turns on <c>get_file</c> alone.
    /// </summary>
    public CachedFile Registered(
        string fileId = "f-1",
        string name = "report.pdf",
        string messageId = "msg-abc123",
        string roomId = "room-crm-frontend")
    {
        var file = new CachedFile
        {
            FileId = fileId,
            MessageId = messageId,
            RoomId = roomId,
            Name = name,
        };

        Files.Register(file);
        return file;
    }

    /// <summary>Puts a file on disk at the path SPEC §2 gives it, with nothing in the table.</summary>
    public string PutOnDisk(string fileId, string name, string content)
    {
        var path = PathOf(fileId, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Root, recursive: true);
        }
        catch (IOException)
        {
            // A leftover temp folder is noise, not a test failure.
        }
    }
}
