namespace PS2Kit.Core.Net;

/// <summary>Result of an HTTP GET. <see cref="Body"/> is null when the server sent no usable body.</summary>
/// <param name="FinalUri">
/// The address that really answered, after the redirects (null when the source cannot tell): a caller that only trusts some
/// hosts checks this one, not only the address it asked for.
/// </param>
public sealed record HttpResult(int Status, byte[]? Body, string? ETag = null, Uri? FinalUri = null)
{
    public bool IsSuccess => Status is >= 200 and < 300;

    /// <summary>
    /// True when the answer came from the host that was asked (https, usual port), or the source cannot tell. For lists and
    /// files without a fixed checksum: a redirect to somewhere else (a hotel's Wi-Fi, a hijacked name) is not the source.
    /// </summary>
    public bool CameFrom(Uri asked) =>
        FinalUri is not { } final
        || (final is { IsAbsoluteUri: true, IsDefaultPort: true } && final.Scheme == Uri.UriSchemeHttps && final.UserInfo.Length == 0
            && string.Equals(final.IdnHost, asked.IdnHost, StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// The server sent (or announced) more bytes than the caller accepts. A kind of <see cref="HttpRequestException"/>, so a caller
/// that only knows "the download failed" needs nothing new.
/// </summary>
public sealed class HttpTooLargeException(string host)
    : HttpRequestException(host + Texts.IHttpSource_HttpTooLargeException);

/// <summary>Minimal HTTP surface used by the title database and the art downloader (fakeable in tests).</summary>
public interface IHttpSource
{
    /// <summary>GET. Returns the status even for 4xx/5xx; throws <see cref="HttpRequestException"/> on network failure.</summary>
    Task<HttpResult> GetAsync(Uri uri, CancellationToken ct);

    /// <summary>GET with extra request headers (e.g. If-None-Match). 304 comes back as a status with no body.</summary>
    Task<HttpResult> GetAsync(Uri uri, IReadOnlyDictionary<string, string> headers, CancellationToken ct) => GetAsync(uri, ct);

    /// <summary>
    /// GET that tells how many bytes of the body have arrived so far. The default hands the whole body over at once (a source that
    /// cannot stream reports its size at the end); the real source reads the body in pieces and stops reading when <paramref name="ct"/> is cancelled.
    /// </summary>
    async Task<HttpResult> GetAsync(Uri uri, IProgress<long>? progress, CancellationToken ct)
    {
        var result = await GetAsync(uri, ct).ConfigureAwait(false);
        if (result.Body is { } body) progress?.Report(body.LongLength);
        return result;
    }

    /// <summary>
    /// GET that refuses a body over <paramref name="maxBytes"/> with <see cref="HttpTooLargeException"/>. The real source refuses by
    /// the announced size and counts while it reads, so the extra bytes never reach the memory; the default (a source that
    /// cannot stream) checks the body it was given.
    /// </summary>
    async Task<HttpResult> GetAsync(Uri uri, long maxBytes, CancellationToken ct, IProgress<long>? progress = null,
        IReadOnlyDictionary<string, string>? headers = null)
    {
        HttpResult result;
        if (headers is not null)
        {
            result = await GetAsync(uri, headers, ct).ConfigureAwait(false);
            if (result.Body is { } body) progress?.Report(body.LongLength);
        }
        else
        {
            result = await GetAsync(uri, progress, ct).ConfigureAwait(false);
        }
        if (result.Body is { } got && got.LongLength > maxBytes) throw new HttpTooLargeException(uri.Host);
        return result;
    }

    /// <summary>HEAD. True for 2xx, false for 404; throws <see cref="HttpRequestException"/> for any other failure.</summary>
    Task<bool> ExistsAsync(Uri uri, CancellationToken ct);
}
