using RocketAgent.Core.Tests.Fakes;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §8, §12.6 — the request for an attachment, measured live: the path
/// <c>/file-upload/&lt;fileId&gt;/&lt;имя файла&gt;</c> from the root of the server with the name
/// URL-encoded, and <c>X-Auth-Token</c> + <c>X-User-Id</c> as the whole of the authorisation.
/// No cookie: the files are not public, and they need no session of their own.
/// </summary>
public sealed class AttachmentRequestShapeTests
{
    private const string FileId = "f-7788";

    /// <summary>
    /// The path is off the root and not under <c>/api/v1</c> — the one request of the client
    /// that leaves the API prefix (SPEC §5, §12.6).
    /// </summary>
    [Fact]
    public async Task AttachmentPathIsFileUploadFileIdName()
    {
        var world = new TestWorld();

        await world.Server.DownloadFileAsync(FileId, "report.pdf");

        Assert.Equal($"/file-upload/{FileId}/report.pdf", Assert.Single(world.FileRequests()).Path);
    }

    /// <summary>
    /// SPEC §8: the name goes out URL-encoded. A raw space in a request line is not a name the
    /// server will match against the one it stored.
    /// </summary>
    [Fact]
    public async Task NameInTheAttachmentUrlIsUrlEncoded()
    {
        var world = new TestWorld();

        await world.Server.DownloadFileAsync(FileId, "june report.pdf");

        Assert.Equal($"/file-upload/{FileId}/june%20report.pdf", Assert.Single(world.FileRequests()).Path);
    }

    /// <summary>
    /// SPEC §12.6: the two headers are enough, and without them the answer is 403. The download
    /// therefore authorises itself the same way every other request does.
    /// </summary>
    [Fact]
    public async Task AttachmentRequestCarriesTheTwoAuthHeadersAndNothingElseIsNeeded()
    {
        var world = new TestWorld();

        await world.Server.DownloadFileAsync(FileId, "report.pdf");

        var request = Assert.Single(world.FileRequests());
        Assert.Equal(
            (TestWorld.Token, TestWorld.MyUserId),
            (request.Header("X-Auth-Token"), request.Header("X-User-Id")));
    }

    /// <summary>
    /// SPEC §12.6: «Никаких cookie». A cookie header here would mean the download rides a
    /// browser session, which is the one thing the measurement ruled out.
    /// </summary>
    [Fact]
    public async Task AttachmentRequestSendsNoCookie()
    {
        var world = new TestWorld();

        await world.Server.DownloadFileAsync(FileId, "report.pdf");

        Assert.False(Assert.Single(world.FileRequests()).HasHeader("Cookie"));
    }

    /// <summary>
    /// SPEC §5: only GET. The read-only promise of §1 is kept by the shape of the request and
    /// not by intention, and a download is no exception to it.
    /// </summary>
    [Fact]
    public async Task AttachmentIsFetchedWithGetAndNothingElse()
    {
        var world = new TestWorld();

        await world.Server.DownloadFileAsync(FileId, "report.pdf");

        Assert.Equal(HttpMethod.Get, Assert.Single(world.FileRequests()).Method);
    }
}
