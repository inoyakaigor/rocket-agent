namespace RocketAgent.Core.Tests.Fakes;

/// <summary>An outgoing request frozen at the moment it left the client.</summary>
internal sealed class RecordedRequest
{
    private readonly Dictionary<string, string> _query = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _headers = new(StringComparer.OrdinalIgnoreCase);

    private RecordedRequest(HttpMethod method, Uri uri)
    {
        Method = method;
        Uri = uri;

        var query = uri.Query;
        if (query.StartsWith('?'))
        {
            query = query[1..];
        }

        foreach (var pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var separator = pair.IndexOf('=');
            var name = separator < 0 ? pair : pair[..separator];
            var value = separator < 0 ? string.Empty : pair[(separator + 1)..];
            _query[Uri.UnescapeDataString(name)] = Uri.UnescapeDataString(value);
        }
    }

    public HttpMethod Method { get; }

    public Uri Uri { get; }

    public string Path => Uri.AbsolutePath;

    public IReadOnlyCollection<string> HeaderNames => _headers.Keys;

    public bool HasQuery(string name) => _query.ContainsKey(name);

    public string? Query(string name) => _query.TryGetValue(name, out var value) ? value : null;

    public bool HasHeader(string name) => _headers.ContainsKey(name);

    public string? Header(string name) => _headers.TryGetValue(name, out var value) ? value : null;

    public static RecordedRequest From(HttpRequestMessage request)
    {
        var recorded = new RecordedRequest(request.Method, request.RequestUri!);

        // NonValidated, not the typed enumerator: enumerating request.Headers hands back
        // already-parsed tokens, and User-Agent is parsed into six space-separated products
        // and comments. Joining those with ", " reconstructs a string that never went on the
        // wire — "Mozilla/5.0, (Windows NT 10.0; …" — so an assertion on the exact header
        // would fail against a client that sent it correctly. NonValidated serialises each
        // header with its own separator, which is what the server actually receives.
        foreach (var header in request.Headers.NonValidated)
        {
            recorded._headers[header.Key] = header.Value.ToString();
        }

        if (request.Content is not null)
        {
            foreach (var header in request.Content.Headers.NonValidated)
            {
                recorded._headers[header.Key] = header.Value.ToString();
            }
        }

        return recorded;
    }

    public override string ToString() => $"{Method} {Uri}";
}
