using RocketAgent.Core.Tests.Fakes;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §2 — the pictures on the toast, which one goes on which toast, and where they come from.
///
/// Both travel inside the binary as embedded resources and are extracted once, to
/// <c>&lt;корень&gt;/icon.png</c> and <c>&lt;корень&gt;/mascot.png</c>. The reason is the shipped
/// build and not convenience: under a single-file publish there is no <c>assets/</c> folder
/// beside the executable, so a picture read from next to the exe would be missing in exactly the
/// build a human installs. One extraction and one path also keep this off the closed list of
/// three platform branches (SPEC §2): both command-driven tools read the same files, so no
/// fourth branch is opened.
///
/// Nothing here reaches a screen and nothing starts a process: the extraction is checked on a
/// throwaway root under <see cref="Path.GetTempPath"/>, and the two command tools are asked what
/// command line they would have built.
/// </summary>
public sealed class ToastIconTests
{
    /// <summary>The 8 bytes every PNG begins with — §12 of the PNG spec, and the only cheap proof
    /// that what landed on disk is a picture and not a stub.</summary>
    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>A root that is never touched — these tests build strings, they do not write.</summary>
    private const string FakeRoot = @"X:\fake-appdata";

    /// <summary>A resource name no build of <c>RocketAgent.Core</c> contains.</summary>
    private const string MissingResource = "RocketAgent.Core.assets.no-such-icon.png";

    private static readonly Notification Toast = new()
    {
        Kind = NotificationKind.Message,
        Room = "CRM Фронтенд",
        Text = "@i.zviagintsev посмотри падение сборки",
    };

    /// <summary>
    /// The whole point of the embedded resource. A watcher published as one file has no
    /// <c>assets/</c> folder next to it, so if the icon were only ever read from beside the
    /// executable it would be present in every development run and absent in the build that is
    /// actually installed — the worst possible place for it to be missing.
    /// </summary>
    [Fact]
    public async Task IconIsExtractedOutOfTheBinaryToTheProductRoot()
    {
        using var root = new TempDataRoot();

        var path = await EnsuredAsync(root.Root);

        Assert.Equal(IconPathUnder(root.Root), path);
        Assert.True(File.Exists(path));
    }

    /// <summary>
    /// What was extracted has to be a picture. <c>notify-send -i</c> and the Windows toast both
    /// answer a file they cannot decode by showing the toast without the icon and saying nothing
    /// — the failure is silent, so the check has to be here.
    /// </summary>
    [Fact]
    public async Task ExtractedIconIsAPng()
    {
        using var root = new TempDataRoot();

        var bytes = await File.ReadAllBytesAsync(await EnsuredAsync(root.Root));

        Assert.Equal(PngSignature, bytes[..PngSignature.Length]);
    }

    /// <summary>
    /// The extraction is asked for on the way to every toast (SPEC §9, step 5), so it must cost
    /// nothing once the file is there. Proven by replacing the file with a pattern of the same
    /// length and finding the pattern still on disk afterwards: an implementation that rewrites
    /// unconditionally would pass a test that only checked the file still exists.
    /// </summary>
    [Fact]
    public async Task IconAlreadyOnDiskIsNotWrittenASecondTime()
    {
        using var root = new TempDataRoot();
        var path = await EnsuredAsync(root.Root);
        var sentinel = Sentinel(new FileInfo(path).Length);
        await File.WriteAllBytesAsync(path, sentinel);

        await EnsuredAsync(root.Root);

        Assert.Equal(sentinel, await File.ReadAllBytesAsync(path));
    }

    /// <summary>
    /// SPEC §2: the root is composed at startup and nothing under it exists until something
    /// makes it. The first toast of a fresh install happens before any other writer has been
    /// there, so the extraction cannot assume a folder.
    /// </summary>
    [Fact]
    public async Task ProductFolderIsCreatedWhenItIsNotThereYet()
    {
        using var root = new TempDataRoot();
        Assert.False(Directory.Exists(root.Root));

        await EnsuredAsync(root.Root);

        Assert.True(File.Exists(IconPathUnder(root.Root)));
    }

    /// <summary>
    /// A resource renamed or dropped from the project file is a build mistake, and it has to
    /// read as one. Silently going on would leave the watcher showing iconless toasts forever
    /// with nobody ever told why, and the reason for that is not findable from the outside.
    /// </summary>
    [Fact]
    public async Task IconMissingFromTheBinaryIsARefusalThatNamesWhatIsMissing()
    {
        using var root = new TempDataRoot();

        var thrown = await Assert.ThrowsAsync<CacheUnavailableException>(
            () => IconAsset.EnsureAsync(MissingResource, IconPathUnder(root.Root), CancellationToken.None));

        Assert.Contains("no-such-icon", thrown.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// And it leaves nothing behind. A zero-byte <c>icon.png</c> is worse than no file at all:
    /// the second call would find a file of the right name, skip the extraction for good, and
    /// the platform would go on failing to decode it without a word.
    /// </summary>
    [Fact]
    public async Task IconMissingFromTheBinaryLeavesNoEmptyFileBehind()
    {
        using var root = new TempDataRoot();

        await Record.ExceptionAsync(
            () => IconAsset.EnsureAsync(MissingResource, IconPathUnder(root.Root), CancellationToken.None));

        Assert.False(File.Exists(IconPathUnder(root.Root)));
    }

    /// <summary>
    /// The mascot travels the same way and for the same reason. A picture that only exists in
    /// <c>assets/</c> is a picture the installed build does not have, and the toast that lost it
    /// says nothing about the loss — it is simply shown without one.
    /// </summary>
    [Fact]
    public async Task MascotIsExtractedOutOfTheBinaryToTheProductRoot()
    {
        using var root = new TempDataRoot();

        var pictures = await ToastPictures.EnsureAsync(root.Root, CancellationToken.None);

        Assert.Equal(MascotPathUnder(root.Root), pictures.MascotPath);
        Assert.True(File.Exists(pictures.MascotPath));
    }

    /// <inheritdoc cref="ExtractedIconIsAPng"/>
    [Fact]
    public async Task ExtractedMascotIsAPng()
    {
        using var root = new TempDataRoot();
        var pictures = await ToastPictures.EnsureAsync(root.Root, CancellationToken.None);

        var bytes = await File.ReadAllBytesAsync(pictures.MascotPath);

        Assert.Equal(PngSignature, bytes[..PngSignature.Length]);
    }

    /// <summary>
    /// Two files and not one written twice. The whole point of the mascot is that a toast from
    /// the agent does not look like a toast from a person, and two names pointing at the same
    /// bytes would pass every other test here.
    /// </summary>
    [Fact]
    public async Task MascotAndProductIconAreTwoDifferentPictures()
    {
        using var root = new TempDataRoot();

        var pictures = await ToastPictures.EnsureAsync(root.Root, CancellationToken.None);

        Assert.NotEqual(
            await File.ReadAllBytesAsync(pictures.IconPath),
            await File.ReadAllBytesAsync(pictures.MascotPath));
    }

    /// <summary>
    /// A message was written by a person, and the product icon is what the reader has learned to
    /// read as "somebody is writing to you" (SPEC §2).
    /// </summary>
    [Fact]
    public void MessageToastCarriesTheProductIcon()
    {
        Assert.Equal(Pictures.IconPath, Pictures.For(NotificationKind.Message));
    }

    /// <summary>
    /// And everything the agent raises carries the mascot, whichever way the run ended: the
    /// picture answers "who is writing", the title answers "what happened", and splitting the
    /// three endings across pictures would leave the reader decoding both.
    /// </summary>
    [Theory]
    [InlineData(NotificationKind.AgentDone)]
    [InlineData(NotificationKind.AgentWaitingUser)]
    [InlineData(NotificationKind.AgentFailed)]
    public void ToastFromTheAgentCarriesTheMascot(NotificationKind kind)
    {
        Assert.Equal(Pictures.MascotPath, Pictures.For(kind));
    }

    /// <summary>
    /// SPEC §2, Linux: <c>notify-send -i &lt;путь&gt; -- &lt;заголовок&gt; &lt;тело&gt;</c>. The
    /// whole sequence is asserted in order because order is the command: <c>-i</c> after
    /// <c>--</c> would be shown as a third line of text, and the path without <c>-i</c> in front
    /// of it would be read as the summary.
    /// </summary>
    [Fact]
    public void LinuxToastNamesThePictureBeforeTheGuardAndTheTexts()
    {
        var command = new NotifySendToast(Pictures).For(Toast);

        Assert.Equal(NotifySendToast.Executable, command.FileName);
        Assert.Equal<string>(
            ["-i", Pictures.IconPath, "--", "Новое сообщение", $"{Toast.Room}\n{Toast.Text}"],
            command.Arguments);
    }

    /// <summary>
    /// And the picture <c>-i</c> points at is the one the kind chose, or the mascot is a file on
    /// disk that nothing ever shows.
    /// </summary>
    [Fact]
    public void LinuxToastFromTheAgentPointsNotifySendAtTheMascot()
    {
        var command = new NotifySendToast(Pictures).For(Toast with { Kind = NotificationKind.AgentFailed });

        Assert.Equal("-i", command.Arguments[0]);
        Assert.Equal(Pictures.MascotPath, command.Arguments[1]);
    }

    /// <summary>
    /// The guard survives the picture. <c>--</c> is what keeps a body that starts with a dash —
    /// a room named <c>-critical</c> opens one — from being read as an option and the toast
    /// refused outright; adding options in front of it must not be an occasion to drop it.
    /// </summary>
    [Fact]
    public void RoomNameStartingWithADashIsStillATextAndNotAnOption()
    {
        var command = new NotifySendToast(Pictures).For(Toast with { Room = "-critical" });

        Assert.Equal<string>(
            ["-i", Pictures.IconPath, "--", "Новое сообщение", $"-critical\n{Toast.Text}"],
            command.Arguments);
    }

    /// <summary>
    /// A deliberate absence, written down so nobody restores it as a bug.
    /// <c>osascript</c>'s <c>display notification</c> takes a title, a subtitle and a sound and
    /// there is no icon among them — the toast is shown under the icon of the application the
    /// script runs as, which is <c>osascript</c> itself. The limitation belongs to the tool, so
    /// there is no flag to add here; inventing one only makes <c>osascript</c> refuse the whole
    /// command and lose the toast that would otherwise have been shown without a picture.
    /// </summary>
    [Fact]
    public void MacOsToastCarriesNoIconPathBecauseOsascriptHasNowhereToPutOne()
    {
        var command = new OsascriptToast().For(Toast);

        Assert.DoesNotContain(command.Arguments, argument => argument == "-i");
        Assert.DoesNotContain(
            command.Arguments,
            argument => argument.Contains("icon", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// The two pictures as the composition root hands them to a toast tool, spelled out rather
    /// than taken from <see cref="CachePaths"/>: a test that reads its expectation off the code
    /// under test cannot notice that code being wrong.
    /// </summary>
    private static readonly ToastPictures Pictures = new()
    {
        IconPath = IconPathUnder(FakeRoot),
        MascotPath = MascotPathUnder(FakeRoot),
    };

    /// <inheritdoc cref="Pictures"/>
    private static string IconPathUnder(string appDataRoot) => PathUnder(appDataRoot, "icon.png");

    /// <inheritdoc cref="Pictures"/>
    private static string MascotPathUnder(string appDataRoot) => PathUnder(appDataRoot, "mascot.png");

    /// <inheritdoc cref="Pictures"/>
    private static string PathUnder(string appDataRoot, string fileName) =>
        Path.Combine(appDataRoot, "Igor Zviagintsev", "Rocket Agent", fileName);

    /// <summary>
    /// The extraction as the watcher asks for it. The token is passed explicitly so this call
    /// says what the signature is rather than leaning on a default.
    /// </summary>
    private static Task<string> EnsuredAsync(string appDataRoot) =>
        IconAsset.EnsureIconAsync(appDataRoot, CancellationToken.None);

    /// <summary>
    /// Bytes of the given length that no extraction would ever produce — the marker that proves
    /// a second call left the file alone. A pattern rather than the last-write time, which on
    /// Windows is coarse enough to be equal across two writes in the same test.
    /// </summary>
    private static byte[] Sentinel(long length) =>
        [.. Enumerable.Range(0, (int)length).Select(index => (byte)(index % 251))];
}
