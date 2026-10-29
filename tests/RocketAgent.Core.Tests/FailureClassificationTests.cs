using System.Net;
using RocketAgent.Core.Tests.Fakes;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §5 — refusal of access and refusal of service are different things. They arrive the
/// same way, as an unsuccessful response, and the reactions are opposite, so the sorting is
/// tested on its own rather than only through the code that acts on it.
/// </summary>
public sealed class FailureClassificationTests
{
    private const string RoomId = "room-refused";

    [Fact]
    public async Task UnsuccessfulResponseSurfacesAsATypedFailure()
    {
        var world = new TestWorld();
        world.Fake.Failure = _ => FakeReply.Error(HttpStatusCode.Forbidden);

        await Assert.ThrowsAsync<RocketRequestFailed>(
            () => world.Server.SyncMessagesAsync(RoomId, SyncChain.Updated, 0, RocketLimits.SyncPageCount));
    }

    [Fact]
    public async Task TypedFailureCarriesTheHttpStatus()
    {
        var world = new TestWorld();
        world.Fake.Failure = _ => FakeReply.Error(HttpStatusCode.Forbidden);

        var failure = await Assert.ThrowsAsync<RocketRequestFailed>(
            () => world.Server.SyncMessagesAsync(RoomId, SyncChain.Updated, 0, RocketLimits.SyncPageCount));

        Assert.Equal(403, failure.Status);
    }

    /// <summary>
    /// "No rights" and "no such message" are the same <c>400</c>; only <c>errorType</c> tells
    /// them apart, so it has to reach the caller (SPEC §5, §7, §12.11).
    /// </summary>
    [Fact]
    public async Task TypedFailureCarriesTheErrorTypeFromTheBody()
    {
        var world = new TestWorld();
        world.Fake.Failure = _ => FakeReply.Error(HttpStatusCode.BadRequest, "error-not-allowed");

        var failure = await Assert.ThrowsAsync<RocketRequestFailed>(
            () => world.Server.SyncMessagesAsync(RoomId, SyncChain.Updated, 0, RocketLimits.SyncPageCount));

        Assert.Equal("error-not-allowed", failure.ErrorType);
    }

    [Fact]
    public async Task TypedFailureCarriesRetryAfterAsADuration()
    {
        var world = new TestWorld();
        world.Fake.Failure = _ => FakeReply.Error(
            HttpStatusCode.TooManyRequests,
            headers: [("Retry-After", "30")]);

        var failure = await Assert.ThrowsAsync<RocketRequestFailed>(
            () => world.Server.SyncMessagesAsync(RoomId, SyncChain.Updated, 0, RocketLimits.SyncPageCount));

        Assert.Equal(TimeSpan.FromSeconds(30), failure.RetryAfter);
    }

    /// <summary>SPEC §12.17: <c>X-Ratelimit-Reset</c> comes in milliseconds.</summary>
    [Fact]
    public async Task TypedFailureCarriesTheRateLimitResetParsedFromMilliseconds()
    {
        var reset = TestWorld.Now.AddSeconds(45);
        var world = new TestWorld();
        world.Fake.Failure = _ => FakeReply.Error(
            HttpStatusCode.TooManyRequests,
            headers: [("X-Ratelimit-Reset", reset.ToUnixTimeMilliseconds().ToString())]);

        var failure = await Assert.ThrowsAsync<RocketRequestFailed>(
            () => world.Server.SyncMessagesAsync(RoomId, SyncChain.Updated, 0, RocketLimits.SyncPageCount));

        Assert.Equal(reset, failure.RateLimitReset);
    }

    [Fact]
    public async Task TypedFailureWithoutRateLimitHeadersHasNoRetryAfter()
    {
        var world = new TestWorld();
        world.Fake.Failure = _ => FakeReply.Error(HttpStatusCode.InternalServerError);

        var failure = await Assert.ThrowsAsync<RocketRequestFailed>(
            () => world.Server.SyncMessagesAsync(RoomId, SyncChain.Updated, 0, RocketLimits.SyncPageCount));

        Assert.Null(failure.RetryAfter);
    }

    /// <summary>SPEC §2: the token reaches no log line and no message, at any level.</summary>
    [Fact]
    public async Task FailureMessageCarriesNoToken()
    {
        var world = new TestWorld();
        world.Fake.Failure = _ => FakeReply.Error(HttpStatusCode.Forbidden);

        var failure = await Assert.ThrowsAsync<RocketRequestFailed>(
            () => world.Server.SyncMessagesAsync(RoomId, SyncChain.Updated, 0, RocketLimits.SyncPageCount));

        Assert.DoesNotContain(TestWorld.Token, failure.Message, StringComparison.Ordinal);
    }

    /// <summary>SPEC §2: a failed request is still a request, so it still gets its log line.</summary>
    [Fact]
    public async Task FailedRequestIsStillLoggedWithItsStatus()
    {
        var world = new TestWorld();
        world.Fake.Failure = _ => FakeReply.Error(HttpStatusCode.Forbidden);

        await Record.ExceptionAsync(
            () => world.Server.SyncMessagesAsync(RoomId, SyncChain.Updated, 0, RocketLimits.SyncPageCount));

        Assert.Contains(world.Log.Messages, m => m.Contains("status=403", StringComparison.Ordinal));
    }

    [Fact]
    public void BadRequestWithNotAllowedIsARefusalOfAccess()
    {
        var failure = new RocketRequestFailed(400, RocketFailure.NotAllowed);

        Assert.Equal(ServerFailureKind.AccessRefused, RocketFailure.Classify(failure));
    }

    /// <summary>
    /// docs/bugs/42: a room that is gone answers the same <c>400</c> as a room we are refused,
    /// and the reaction has to be the same one — asking again every minute changes nothing.
    /// </summary>
    [Fact]
    public void BadRequestWithRoomNotFoundIsARefusalOfAccess()
    {
        var failure = new RocketRequestFailed(400, RocketFailure.RoomNotFound);

        Assert.Equal(ServerFailureKind.AccessRefused, RocketFailure.Classify(failure));
    }

    [Fact]
    public void ForbiddenIsARefusalOfAccess()
    {
        var failure = new RocketRequestFailed(403);

        Assert.Equal(ServerFailureKind.AccessRefused, RocketFailure.Classify(failure));
    }

    [Fact]
    public void TooManyRequestsIsRateLimiting()
    {
        var failure = new RocketRequestFailed(429);

        Assert.Equal(ServerFailureKind.RateLimited, RocketFailure.Classify(failure));
    }

    [Theory]
    [InlineData(500)]
    [InlineData(502)]
    [InlineData(503)]
    [InlineData(504)]
    public void ServerSideStatusIsARefusalOfService(int status)
    {
        var failure = new RocketRequestFailed(status);

        Assert.Equal(ServerFailureKind.Unavailable, RocketFailure.Classify(failure));
    }

    /// <summary>
    /// A dropped connection sits in the same row of the SPEC §5 table as <c>5xx</c>: skip the
    /// tick, touch no counter.
    /// </summary>
    [Fact]
    public void NetworkFailureIsARefusalOfService()
    {
        Assert.Equal(
            ServerFailureKind.Unavailable,
            RocketFailure.Classify(new HttpRequestException("connection reset by peer")));
    }

    [Fact]
    public void TimeoutIsARefusalOfService()
    {
        Assert.Equal(
            ServerFailureKind.Unavailable,
            RocketFailure.Classify(new TaskCanceledException("the request timed out", new TimeoutException())));
    }
}
