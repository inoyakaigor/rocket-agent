using System.Net;
using System.Text;

namespace RocketAgent.Core.Tests.Fakes;

/// <summary>
/// Stands in for the network: records every outgoing request and answers with canned JSON.
/// Nothing here ever reaches a socket.
/// </summary>
internal sealed class RecordingHandler : HttpMessageHandler
{
    private readonly Func<RecordedRequest, FakeReply> _respond;
    private readonly List<RecordedRequest> _requests = [];

    public RecordingHandler(Func<RecordedRequest, FakeReply> respond) => _respond = respond;

    public IReadOnlyList<RecordedRequest> Requests => _requests;

    public IEnumerable<RecordedRequest> To(string absolutePath) =>
        _requests.Where(r => r.Path == absolutePath);

    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        var recorded = RecordedRequest.From(request);
        _requests.Add(recorded);

        var reply = _respond(recorded);
        if (reply.Transport is not null)
        {
            // SPEC §5: a network failure and a timeout never produce a response at all, so the
            // client must meet them as an exception and not as a status it can read.
            return Task.FromException<HttpResponseMessage>(reply.Transport);
        }

        var response = new HttpResponseMessage(reply.Status)
        {
            RequestMessage = request,
            Content = new StringContent(reply.Body, Encoding.UTF8, "application/json"),
        };

        foreach (var (name, value) in reply.Headers)
        {
            // Without validation: Retry-After and the X-Ratelimit-* trio have to arrive exactly
            // as the server wrote them, including values the typed parsers would reshape.
            response.Headers.TryAddWithoutValidation(name, value);
        }

        return Task.FromResult(response);
    }
}
