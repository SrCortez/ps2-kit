using System.Net;

namespace PS2Kit.Core.Net;

/// <summary>Real <see cref="IHttpSource"/> over a single shared <see cref="HttpClient"/>.</summary>
public sealed class HttpSource : IHttpSource
{
    /// <summary>Ceiling for a GET whose caller names none: nothing the program downloads comes near it.</summary>
    public const long DefaultMaxBytes = 64L * 1024 * 1024;

    private const int Retries = 2;

    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(20);
    private static readonly HttpClient Shared = CreateClient(new HttpClient(), RequestTimeout);

    private readonly HttpClient _client;
    private readonly TimeSpan _idleTimeout;
    private readonly TimeSpan _retryDelay;

    /// <summary>
    /// After this long, a body must have arrived at <see cref="MinBytesPerSecond"/> on average. Without it, a server that sends
    /// a little at a time, always inside the idle timeout, would hold a download for hours.
    /// </summary>
    private readonly TimeSpan _slowGrace = TimeSpan.FromSeconds(60);

    internal const int MinBytesPerSecond = 2048;

    public HttpSource()
    {
        _client = Shared;
        _idleTimeout = TimeSpan.FromSeconds(30);
        _retryDelay = TimeSpan.FromMilliseconds(500);
    }

    /// <summary>
    /// For tests: answers come from <paramref name="handler"/> and the waits are the caller's. <paramref name="requestTimeout"/> is
    /// how long the headers may take, <paramref name="idleTimeout"/> how long the body may stay silent between two pieces, and
    /// <paramref name="retryDelay"/> the pause before a new attempt (multiplied by the attempt number).
    /// </summary>
    internal HttpSource(HttpMessageHandler handler, TimeSpan requestTimeout, TimeSpan idleTimeout, TimeSpan retryDelay,
        TimeSpan? slowGrace = null)
    {
        if (slowGrace is { } grace) _slowGrace = grace;
        _client = CreateClient(new HttpClient(handler), requestTimeout);
        _idleTimeout = idleTimeout;
        _retryDelay = retryDelay;
    }

    private static HttpClient CreateClient(HttpClient client, TimeSpan requestTimeout)
    {
        // With ResponseHeadersRead this only covers the wait for the headers; the body has its own idle timeout.
        client.Timeout = requestTimeout;
        var version = typeof(HttpSource).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";
        client.DefaultRequestHeaders.UserAgent.ParseAdd("PS2Kit/" + version);
        return client;
    }

    public Task<HttpResult> GetAsync(Uri uri, CancellationToken ct) =>
        GetCoreAsync(uri, null, null, DefaultMaxBytes, ct);

    public Task<HttpResult> GetAsync(Uri uri, IReadOnlyDictionary<string, string> headers, CancellationToken ct) =>
        GetCoreAsync(uri, headers, null, DefaultMaxBytes, ct);

    public Task<HttpResult> GetAsync(Uri uri, IProgress<long>? progress, CancellationToken ct) =>
        GetCoreAsync(uri, null, progress, DefaultMaxBytes, ct);

    public Task<HttpResult> GetAsync(Uri uri, long maxBytes, CancellationToken ct, IProgress<long>? progress = null,
        IReadOnlyDictionary<string, string>? headers = null) =>
        GetCoreAsync(uri, headers, progress, maxBytes, ct);

    private async Task<HttpResult> GetCoreAsync(Uri uri, IReadOnlyDictionary<string, string>? headers, IProgress<long>? progress,
        long maxBytes, CancellationToken ct)
    {
        using var response = await SendWithRetryAsync(HttpMethod.Get, uri, headers, ct).ConfigureAwait(false);
        var status = (int)response.StatusCode;
        var etag = ETagOf(response);
        // After the redirects HttpClient follows by itself, the request of the response is the last one made.
        var final = response.RequestMessage?.RequestUri ?? uri;
        if (!response.IsSuccessStatusCode) return new HttpResult(status, null, etag, final);

        var announced = response.Content.Headers.ContentLength;
        if (announced > maxBytes) throw new HttpTooLargeException(uri.Host);

        // The client's own timeout ended with the headers. From here on the wait is for the next piece of the body: a download of
        // any size goes on while bytes arrive, and a connection that went silent ends as "tempo esgotado" instead of hanging.
        using var idle = CancellationTokenSource.CreateLinkedTokenSource(ct);
        try
        {
            idle.CancelAfter(_idleTimeout);
            await using var stream = await response.Content.ReadAsStreamAsync(idle.Token).ConfigureAwait(false);
            using var buffer = new MemoryStream(announced is { } length and > 0 ? (int)Math.Min(length, int.MaxValue / 2) : 0);
            var chunk = new byte[81920];
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (true)
            {
                idle.CancelAfter(_idleTimeout);
                var read = await stream.ReadAsync(chunk, idle.Token).ConfigureAwait(false);
                if (read <= 0) break;
                // The announced size may be missing or a lie: the bytes are counted as they arrive.
                if (buffer.Length + read > maxBytes) throw new HttpTooLargeException(uri.Host);
                buffer.Write(chunk, 0, read);
                progress?.Report(buffer.Length);
                if (clock.Elapsed > _slowGrace && buffer.Length < clock.Elapsed.TotalSeconds * MinBytesPerSecond)
                    throw new HttpRequestException(Texts.HttpSource_GetCoreAsync + uri.Host + ".");
            }
            return new HttpResult(status, buffer.ToArray(), etag, final);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new HttpRequestException(Texts.HttpSource_GetCoreAsync + uri.Host + ".");
        }
        catch (OperationCanceledException)
        {
            ct.ThrowIfCancellationRequested();   // the caller's own token, not the inner one
            throw;
        }
        catch (IOException e)
        {
            // The connection dropped in the middle of the body: a network failure like any other for the callers.
            throw new HttpRequestException(Texts.HttpSource_GetCoreAsync2 + uri.Host + Texts.HttpSource_GetCoreAsync3, e);
        }
    }

    /// <summary>The ETag exactly as the server wrote it, including a weak <c>W/</c> prefix, so it can be sent back in If-None-Match.</summary>
    internal static string? ETagOf(HttpResponseMessage response) => response.Headers.ETag?.ToString();

    public async Task<bool> ExistsAsync(Uri uri, CancellationToken ct)
    {
        using var response = await SendWithRetryAsync(HttpMethod.Head, uri, null, ct).ConfigureAwait(false);
        if (response.IsSuccessStatusCode) return true;
        if (response.StatusCode == HttpStatusCode.NotFound) return false;
        throw new HttpRequestException(TextFormat.With(Texts.HttpSource_Answered, uri.Host, (int)response.StatusCode));
    }

    private async Task<HttpResponseMessage> SendWithRetryAsync(HttpMethod method, Uri uri, IReadOnlyDictionary<string, string>? headers, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            var last = attempt >= Retries;
            try
            {
                using var request = new HttpRequestMessage(method, uri);
                if (headers is not null)
                    foreach (var (name, value) in headers) request.Headers.TryAddWithoutValidation(name, value);
                var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                if ((int)response.StatusCode < 500 || last) return response;
                response.Dispose();
            }
            catch (HttpRequestException) when (!last)
            {
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                // HttpClient timeout, not a user cancel.
                if (last) throw new HttpRequestException(Texts.HttpSource_SendWithRetryAsync + uri.Host + ".");
            }
            await Task.Delay(_retryDelay * (attempt + 1), ct).ConfigureAwait(false);
        }
    }
}
