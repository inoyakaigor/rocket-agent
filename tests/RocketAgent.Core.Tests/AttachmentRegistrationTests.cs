using RocketAgent.Core.Tests.Fakes;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §8, first half: an attachment is registered in <c>files</c> whenever its message is
/// written — always — and downloaded on the spot only where the message concerns the user
/// personally. Registration is not a download: it is a row, and a row costs no request.
/// </summary>
public sealed class AttachmentRegistrationTests
{
    private const string FileId = "f-7788";

    private const string FileName = "report.pdf";

    private const string MessageId = "msg-abc123";

    private const string RoomId = "room-crm-frontend";

    /// <summary>
    /// SPEC §8: «Вложения регистрируются в <c>files</c> всегда, при записи сообщения» — the mark
    /// decides what is downloaded, never what is registered. A row that appears only for the
    /// messages addressed to the user would leave <c>get_file</c> nothing to resolve for
    /// everything else, and the lazy half of §8 would have no rows to be lazy about.
    /// </summary>
    [Theory]
    [InlineData(MentionsMeState.None)]
    [InlineData(MentionsMeState.Personal)]
    [InlineData(MentionsMeState.Everyone)]
    public async Task AttachmentIsRegisteredWhateverTheMentionsMark(MentionsMeState mark)
    {
        using var world = new AttachmentWorld();

        await world.WriteAsync(MessageWithAttachment(), mark);

        Assert.Equal(FileId, Assert.Single(world.Files.All).FileId);
    }

    /// <summary>
    /// The registered row names the message and the room it came from — the two columns of
    /// SPEC §4 that make a file findable from the transcript it hangs on.
    /// </summary>
    [Fact]
    public async Task RegisteredRowNamesTheMessageAndTheRoomTheAttachmentCameFrom()
    {
        using var world = new AttachmentWorld();

        await world.WriteAsync(MessageWithAttachment());

        var file = Assert.Single(world.Files.ForMessage(MessageId));
        Assert.Equal((MessageId, RoomId), (file.MessageId, file.RoomId));
    }

    /// <summary>
    /// SPEC §8: a registration is a row and nothing more. A message that does not concern the
    /// user leaves its attachment on the server until somebody asks for it — the whole point of
    /// the lazy half, and the difference between a row and 448 KB down the wire per attachment
    /// in every machine-noise channel of §12.10.
    /// </summary>
    [Fact]
    public async Task RegisteringAnAttachmentAsksTheServerForNothing()
    {
        using var world = new AttachmentWorld();

        await world.WriteAsync(MessageWithAttachment(), MentionsMeState.None);

        Assert.Empty(world.FileRequests());
    }

    /// <summary>And the row it left behind says so: not downloaded yet (SPEC §4).</summary>
    [Fact]
    public async Task RegisteredAttachmentHasNoLocalPathUntilSomethingDownloadsIt()
    {
        using var world = new AttachmentWorld();

        await world.WriteAsync(MessageWithAttachment(), MentionsMeState.None);

        Assert.Null(world.Files.Find(FileId)!.LocalPath);
    }

    /// <summary>
    /// A message with no <c>attachments[]</c> writes no row. An empty registration would put a
    /// file id nobody can download behind every line of every chat.
    /// </summary>
    [Fact]
    public async Task MessageWithoutAttachmentsRegistersNoRow()
    {
        using var world = new AttachmentWorld();

        await world.WriteAsync(ServerJson.Message(MessageId, RoomId, TestWorld.Now));

        Assert.Empty(world.Files.All);
    }

    /// <summary>
    /// SPEC §8: «Скачиваются автоматически там, где сообщение касается пользователя» — and
    /// <see cref="MentionsMeState.Personal"/> is exactly that address, computed by step 4 of
    /// SPEC §9 from structural fields alone.
    /// </summary>
    [Fact]
    public async Task PersonalMessageDownloadsItsAttachmentWithoutWaitingToBeAsked()
    {
        using var world = new AttachmentWorld();

        await world.WriteAsync(MessageWithAttachment(), MentionsMeState.Personal);

        Assert.True(File.Exists(world.PathOf(FileId, FileName)));
    }

    /// <summary>And the row then claims it, so <c>get_file</c> will not fetch it a second time.</summary>
    [Fact]
    public async Task AutomaticDownloadFillsTheLocalPathOfTheRow()
    {
        using var world = new AttachmentWorld();

        await world.WriteAsync(MessageWithAttachment(), MentionsMeState.Personal);

        Assert.Equal(world.PathOf(FileId, FileName), world.Files.Find(FileId)!.LocalPath);
    }

    /// <summary>
    /// SPEC §8 draws the line at «касается пользователя», and SPEC §9 spells that out as a
    /// personal address. An <c>@all</c> is not one: it counts, but it goes into the room's
    /// digest, and downloading every attachment of every announcement in every channel would
    /// undo the laziness the second half of §8 exists for.
    /// </summary>
    [Theory]
    [InlineData(MentionsMeState.None)]
    [InlineData(MentionsMeState.Everyone)]
    public async Task AttachmentOfAMessageNotAddressedToTheUserStaysLazy(MentionsMeState mark)
    {
        using var world = new AttachmentWorld();

        await world.WriteAsync(MessageWithAttachment(), mark);

        Assert.Empty(world.FileRequests());
    }

    /// <summary>
    /// SPEC §8, §12.6: the name lives URL-encoded inside the attachment's link, and the column
    /// keeps the decoded one — the name a human sees in the client. Spelled with the name
    /// measured live in §12.6, spaces, Cyrillic and comma included.
    /// </summary>
    [Fact]
    public async Task NameOfTheRegisteredFileIsDecodedOutOfTheLink()
    {
        using var world = new AttachmentWorld();
        const string measured = "Clipboard - 25 июня 2026 г., 9:24.png";

        await world.WriteAsync(MessageWithAttachment(name: measured));

        Assert.Equal(measured, world.Files.Find(FileId)!.Name);
    }

    private static string MessageWithAttachment(string name = FileName) =>
        ServerJson.Message(
            MessageId,
            RoomId,
            TestWorld.Now,
            attachments: [ServerJson.Attachment(FileId, name)]);
}
