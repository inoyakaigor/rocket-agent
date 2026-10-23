namespace RocketAgent.Core.Tests;

/// <summary>
/// docs/bugs/37 — the attachments of a message, and above all the identifier
/// <c>get_file</c> is called with.
///
/// Measured 23 October: an agent was asked for a screencast, had only the message's own id to
/// offer, and was answered «attachment 'cENpNo9ro9ctnQAKG' is not registered in the cache». The
/// file was in the cache under <c>6adb55cc38d8760ddcd0b538</c>, already downloaded. Nothing in
/// the MCP answer carried that id, so the operation was declared and unusable.
/// </summary>
public sealed class MessageFilesTests
{
    /// <summary>The real message from that day, cut to what matters.</summary>
    private const string Screencast = """
        {"_id":"cENpNo9ro9ctnQAKG","msg":"вот",
         "file":{"_id":"6adb55cc38d8760ddcd0b538","name":"Screen Recording.mov","type":"video/quicktime","size":60982302},
         "files":[{"_id":"6adb55cc38d8760ddcd0b538","name":"Screen Recording.mov","type":"video/quicktime","size":60982302}]}
        """;

    /// <summary>
    /// The identifier comes first, because it is the only part the caller has to copy. Without
    /// it the whole field would be decoration.
    /// </summary>
    [Fact]
    public void TheAttachmentIdIsTheFirstThingSaid()
    {
        var rendered = MessageFiles.Of(Screencast);

        Assert.StartsWith("6adb55cc38d8760ddcd0b538", rendered, StringComparison.Ordinal);
    }

    /// <summary>And it is the file's id, never the message's — that confusion is the bug.</summary>
    [Fact]
    public void TheMessageIdIsNotOfferedAsTheAttachmentId()
    {
        Assert.DoesNotContain("cENpNo9ro9ctnQAKG", MessageFiles.Of(Screencast)!, StringComparison.Ordinal);
    }

    /// <summary>
    /// The name and the size ride along, so a person can tell a screenshot from a sixty-megabyte
    /// screencast before asking for it.
    /// </summary>
    [Fact]
    public void TheNameAndTheSizeAreThere()
    {
        var rendered = MessageFiles.Of(Screencast)!;

        Assert.Contains("Screen Recording.mov", rendered, StringComparison.Ordinal);
        Assert.Contains("58.2 МБ", rendered, StringComparison.Ordinal);
    }

    /// <summary>A message with nothing attached costs nothing — the common case.</summary>
    [Theory]
    [InlineData("""{"_id":"m1","msg":"привет"}""")]
    [InlineData("""{"_id":"m1","msg":"привет","files":[]}""")]
    [InlineData("")]
    public void AMessageWithoutAttachmentsSaysNothing(string raw)
    {
        Assert.Null(MessageFiles.Of(raw));
    }

    /// <summary>Several attachments are listed, each with its own identifier.</summary>
    [Fact]
    public void EveryAttachmentIsListed()
    {
        var raw = """
            {"_id":"m1","files":[
              {"_id":"f1","name":"one.png","size":12787},
              {"_id":"f2","name":"two.png","size":123314}]}
            """;

        var rendered = MessageFiles.Of(raw)!;

        Assert.Contains("f1 one.png", rendered, StringComparison.Ordinal);
        Assert.Contains("f2 two.png", rendered, StringComparison.Ordinal);
    }

    /// <summary>
    /// A long list is cut by whole attachments and says how many are left. Half an identifier is
    /// worse than none: it gets pasted into <c>get_file</c> and refused.
    /// </summary>
    [Fact]
    public void ALongListIsCutByWholeAttachments()
    {
        var many = string.Join(',', Enumerable.Range(1, 20).Select(at =>
            $$"""{"_id":"file-{{at}}","name":"длинное-имя-вложения-{{at}}.png","size":262527}"""));

        var rendered = MessageFiles.Of($$"""{"_id":"m1","files":[{{many}}]}""")!;

        Assert.Contains("ещё ", rendered, StringComparison.Ordinal);
        Assert.DoesNotContain("file-20", rendered, StringComparison.Ordinal);
    }

    /// <summary>
    /// Raw that cannot be read is not a reason to lose the message: its text is what the reader
    /// came for.
    /// </summary>
    [Fact]
    public void UnreadableRawIsSurvived()
    {
        Assert.Null(MessageFiles.Of("{не json"));
    }

    /// <summary>
    /// And it is on the row, which is the whole lesson of docs/bugs/20 and 24: the two surfaces
    /// of SPEC §11 share no renderer, so a field put in one of them is absent from the other.
    /// </summary>
    [Fact]
    public void TheRowCarriesItAndNotOnlyTheTranscript()
    {
        var message = new CachedMessage
        {
            Id = "cENpNo9ro9ctnQAKG",
            RoomId = "room-dm",
            Author = "n.zaikin",
            Ts = DateTimeOffset.UnixEpoch,
            UpdatedAt = DateTimeOffset.UnixEpoch,
            Text = "вот",
            Raw = Screencast,
        };

        Assert.Contains("6adb55cc38d8760ddcd0b538", message.Files!, StringComparison.Ordinal);
    }
}
