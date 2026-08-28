using RocketAgent.Core.Tests.Fakes;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §2, §8: <c>cache\files\&lt;file_id&gt;\&lt;исходное имя файла&gt;</c>. The id is a folder of
/// its own precisely so two attachments with the same name cannot overwrite each other while
/// the original name stays readable.
/// </summary>
public sealed class AttachmentPathTests
{
    /// <summary>
    /// The reason the id is a folder and not a prefix. Two screenshots pasted into two chats
    /// carry the very same name — <c>image.png</c>, or the clipboard name of §12.6 — and one of
    /// them silently becoming the other is data loss no column would show.
    /// </summary>
    [Fact]
    public async Task TwoAttachmentsWithTheSameNameDoNotOverwriteEachOther()
    {
        using var world = new AttachmentWorld();
        world.Registered("f-first", "image.png", messageId: "msg-one");
        world.Registered("f-second", "image.png", messageId: "msg-two");
        world.Fake.FileContent = fileId => $"байты {fileId}";

        var first = await world.Operations.GetFileAsync("f-first");
        var second = await world.Operations.GetFileAsync("f-second");

        Assert.Equal(
            ["байты f-first", "байты f-second"],
            new[] { await File.ReadAllTextAsync(first), await File.ReadAllTextAsync(second) });
    }

    /// <summary>
    /// SPEC §8, §12.6: the name is URL-encoded in the link and decoded on its way to disk.
    /// Spaces, Cyrillic and a comma are what the measured clipboard name is made of, and
    /// <c>%D0%9E%D1%82%D1%87%D1%91%D1%82</c> on disk is not a readable original name.
    /// </summary>
    [Fact]
    public async Task DecodedNameWithSpacesCyrillicAndCommasIsTheNameOnDisk()
    {
        using var world = new AttachmentWorld();
        const string name = "Отчёт за июнь, финальный.png";

        await world.WriteAsync(
            ServerJson.Message(
                "msg-abc123",
                "room-crm-frontend",
                TestWorld.Now,
                attachments: [ServerJson.Attachment("f-7788", name)]),
            MentionsMeState.Personal);

        Assert.True(File.Exists(world.PathOf("f-7788", name)));
    }
}
