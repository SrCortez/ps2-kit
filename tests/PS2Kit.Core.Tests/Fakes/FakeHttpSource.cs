using PS2Kit.Core.Net;

namespace PS2Kit.Core.Tests.Fakes;

/// <summary>Configurable in-memory <see cref="IHttpSource"/>; never touches the network.</summary>
public sealed class FakeHttpSource : IHttpSource
{
    private readonly Dictionary<string, (int Status, byte[]? Body)> _responses = new();
    private readonly HashSet<string> _throwing = new();
    private readonly (int Status, byte[]? Body)? _default;
    private bool _throwAll;
    private int _getCalls;
    private int _existsCalls;

    /// <summary>Every request answers 404 with no body until configured otherwise.</summary>
    public FakeHttpSource() { }

    /// <summary>Every GET answers 200 with <paramref name="body"/> (UTF-8).</summary>
    public FakeHttpSource(string body) => _default = (200, System.Text.Encoding.UTF8.GetBytes(body));

    /// <summary>Every request throws <see cref="HttpRequestException"/>.</summary>
    public static FakeHttpSource Offline() => new() { _throwAll = true };

    public int GetCalls => _getCalls;
    public int ExistsCalls => _existsCalls;
    public List<Uri> Requested { get; } = new();
    public IReadOnlyDictionary<string, string> LastHeaders { get; private set; } = new Dictionary<string, string>();
    private readonly Dictionary<string, (string Body, string ETag)> _etagged = new();

    /// <summary>200 with <paramref name="body"/> and an ETag; a request whose If-None-Match equals it gets 304.</summary>
    public FakeHttpSource RespondWithETag(string url, string body, string etag)
    {
        _etagged[url] = (body, etag);
        return this;
    }

    public Task<HttpResult> GetAsync(Uri uri, IReadOnlyDictionary<string, string> headers, CancellationToken ct)
    {
        LastHeaders = headers;
        if (_etagged.TryGetValue(uri.ToString(), out var e))
        {
            Interlocked.Increment(ref _getCalls);
            lock (Requested) Requested.Add(uri);
            if (_throwAll) throw new HttpRequestException("offline (fake)");
            return Task.FromResult(headers.TryGetValue("If-None-Match", out var inm) && inm == e.ETag
                ? new HttpResult(304, null, e.ETag)
                : new HttpResult(200, System.Text.Encoding.UTF8.GetBytes(e.Body), e.ETag));
        }
        return GetAsync(uri, ct);
    }

    public FakeHttpSource Respond(string url, int status, byte[]? body = null)
    {
        _responses[url] = (status, body);
        return this;
    }

    public FakeHttpSource Respond(string url, int status, string body) =>
        Respond(url, status, System.Text.Encoding.UTF8.GetBytes(body));

    public FakeHttpSource ThrowFor(string url)
    {
        _throwing.Add(url);
        return this;
    }

    public Task<HttpResult> GetAsync(Uri uri, CancellationToken ct)
    {
        Interlocked.Increment(ref _getCalls);
        lock (Requested) Requested.Add(uri);
        var (status, body) = Lookup(uri);
        return Task.FromResult(new HttpResult(status, body));
    }

    public Task<bool> ExistsAsync(Uri uri, CancellationToken ct)
    {
        Interlocked.Increment(ref _existsCalls);
        lock (Requested) Requested.Add(uri);
        var (status, _) = Lookup(uri);
        return Task.FromResult(status is >= 200 and < 300);
    }

    private (int Status, byte[]? Body) Lookup(Uri uri)
    {
        var key = uri.ToString();
        if (_throwAll || _throwing.Contains(key)) throw new HttpRequestException("offline (fake)");
        if (_responses.TryGetValue(key, out var r)) return r;
        return _default ?? (404, null);
    }
}
