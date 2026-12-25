using System.Net;
using System.Net.Http.Headers;
using PS2Kit.Core.Net;

namespace PS2Kit.Core.Tests.Net;

/// <summary>The real source over a fake handler: no network, and the waits are a few milliseconds.</summary>
public class HttpSourceTests
{
    private static readonly Uri Url = new("https://exemplo.test/arquivo.bin");
    private static readonly TimeSpan Long = TimeSpan.FromSeconds(30);

    [Theory]
    [InlineData("\"abc\"", false, "\"abc\"")]
    [InlineData("\"abc\"", true, "W/\"abc\"")]
    public void The_etag_keeps_the_weak_prefix_so_it_can_be_sent_back_verbatim(string tag, bool weak, string expected)
    {
        using var response = new HttpResponseMessage(HttpStatusCode.OK);
        response.Headers.ETag = new EntityTagHeaderValue(tag, weak);
        Assert.Equal(expected, HttpSource.ETagOf(response));
    }

    [Fact]
    public void No_etag_is_null()
    {
        using var response = new HttpResponseMessage(HttpStatusCode.OK);
        Assert.Null(HttpSource.ETagOf(response));
    }

    private sealed class Handler(Func<HttpRequestMessage, int, CancellationToken, Task<HttpResponseMessage>> answer) : HttpMessageHandler
    {
        private int _calls;
        public int Calls => _calls;
        public List<HttpRequestMessage> Seen { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            lock (Seen) Seen.Add(request);
            return answer(request, Interlocked.Increment(ref _calls), ct);
        }
    }

    /// <summary>A body that arrives the way the test says: each step gives the next piece, waits, or throws.</summary>
    private sealed class ScriptedStream(params Func<CancellationToken, Task<byte[]>>[] steps) : Stream
    {
        private int _next;
        public int Reads => _next;

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();   // as a real network stream does
            if (_next >= steps.Length) return 0;
            var piece = await steps[_next++](ct).ConfigureAwait(false);
            piece.CopyTo(buffer);
            return piece.Length;
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) =>
            ReadAsync(buffer.AsMemory(offset, count), ct).AsTask();

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private static Func<CancellationToken, Task<byte[]>> Piece(int size) => _ => Task.FromResult(new byte[size]);

    /// <summary>A connection that went silent: nothing more arrives until somebody gives up.</summary>
    private static Func<CancellationToken, Task<byte[]>> Silence() => async ct =>
    {
        await Task.Delay(Timeout.Infinite, ct).ConfigureAwait(false);
        return [];
    };

    private static HttpSource Source(Handler handler, TimeSpan? request = null, TimeSpan? idle = null) =>
        new(handler, request ?? Long, idle ?? Long, TimeSpan.Zero);

    private static Handler Always(Func<HttpResponseMessage> response) => new((_, _, _) => Task.FromResult(response()));

    private static HttpResponseMessage Ok(Stream body) => new(HttpStatusCode.OK) { Content = new StreamContent(body) };

    [Fact]
    public async Task A_5xx_answer_is_tried_again_until_it_works()
    {
        var handler = new Handler((_, call, _) => Task.FromResult(call < 3
            ? new HttpResponseMessage(HttpStatusCode.BadGateway)
            : new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, 3]) }));
        var result = await Source(handler).GetAsync(Url, default);
        Assert.Equal(200, result.Status);
        Assert.Equal(new byte[] { 1, 2, 3 }, result.Body);
        Assert.Equal(3, handler.Calls);
    }

    [Fact]
    public async Task A_5xx_that_never_goes_away_comes_back_as_a_status_after_three_attempts()
    {
        var handler = Always(() => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        var result = await Source(handler).GetAsync(Url, default);
        Assert.Equal(503, result.Status);
        Assert.Null(result.Body);
        Assert.Equal(3, handler.Calls);
    }

    [Theory]
    [InlineData(403)]
    [InlineData(429)]
    [InlineData(404)]
    public async Task A_4xx_answer_is_not_repeated(int status)
    {
        var handler = Always(() => new HttpResponseMessage((HttpStatusCode)status));
        var result = await Source(handler).GetAsync(Url, default);
        Assert.Equal(status, result.Status);
        Assert.Null(result.Body);
        Assert.Equal(1, handler.Calls);
    }

    [Theory]
    [InlineData(403)]
    [InlineData(429)]
    public async Task Head_limited_by_the_server_fails_at_once_instead_of_saying_the_file_does_not_exist(int status)
    {
        var handler = Always(() => new HttpResponseMessage((HttpStatusCode)status));
        await Assert.ThrowsAsync<HttpRequestException>(() => Source(handler).ExistsAsync(Url, default));
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task Head_tells_found_from_not_found()
    {
        Assert.True(await Source(Always(() => new HttpResponseMessage(HttpStatusCode.OK))).ExistsAsync(Url, default));
        var missing = Always(() => new HttpResponseMessage(HttpStatusCode.NotFound));
        Assert.False(await Source(missing).ExistsAsync(Url, default));
        Assert.Equal(HttpMethod.Head, missing.Seen[0].Method);
    }

    [Fact]
    public async Task A_network_failure_is_tried_three_times_and_then_thrown()
    {
        var handler = new Handler((_, _, _) => throw new HttpRequestException("sem rede (teste)"));
        await Assert.ThrowsAsync<HttpRequestException>(() => Source(handler).GetAsync(Url, default));
        Assert.Equal(3, handler.Calls);
    }

    [Fact]
    public async Task Headers_that_never_come_end_as_a_timeout_failure_not_as_a_cancel()
    {
        var handler = new Handler(async (_, _, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        var e = await Assert.ThrowsAsync<HttpRequestException>(
            () => Source(handler, request: TimeSpan.FromMilliseconds(30)).GetAsync(Url, default));
        Assert.Equal("Tempo esgotado ao acessar exemplo.test.", e.Message);
        Assert.Equal(3, handler.Calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_body_that_stops_in_the_middle_ends_as_a_timeout_failure(bool withProgress)
    {
        var body = new ScriptedStream(Piece(1000), Silence());
        var source = Source(Always(() => Ok(body)), idle: TimeSpan.FromMilliseconds(40));
        var seen = new List<long>();
        var progress = withProgress ? new Inline(seen.Add) : null;

        var e = await Assert.ThrowsAsync<HttpRequestException>(() => source.GetAsync(Url, progress, default));

        Assert.Equal("Tempo esgotado ao baixar de exemplo.test.", e.Message);
        if (withProgress) Assert.Equal([1000L], seen);
    }

    [Fact]
    public async Task A_slow_body_that_keeps_arriving_is_not_cut_by_the_idle_timeout()
    {
        // 6 pieces 800 ms apart take longer than the 4 s of silence allowed, and still arrive whole: the clock restarts at each piece.
        // The wide gap between 800 ms and 4 s is on purpose: a busy build machine once held a 150 ms wait for over 1 s.
        static Func<CancellationToken, Task<byte[]>> Slow() => async ct =>
        {
            await Task.Delay(800, ct);
            return new byte[10];
        };
        var body = new ScriptedStream(Enumerable.Range(0, 6).Select(_ => Slow()).ToArray());
        var result = await Source(Always(() => Ok(body)), idle: TimeSpan.FromSeconds(4)).GetAsync(Url, default);
        Assert.Equal(60, result.Body!.Length);
    }

    [Fact]
    public async Task A_body_that_drips_too_slowly_for_too_long_ends_as_a_timeout_failure()
    {
        // 10 bytes every 30 ms never trips the idle timeout, but is far under the minimum speed once the grace is over.
        static Func<CancellationToken, Task<byte[]>> Drip() => async ct =>
        {
            await Task.Delay(30, ct);
            return new byte[10];
        };
        var body = new ScriptedStream(Enumerable.Range(0, 200).Select(_ => Drip()).ToArray());
        var source = new HttpSource(Always(() => Ok(body)), Long, TimeSpan.FromSeconds(5), TimeSpan.Zero, slowGrace: TimeSpan.FromMilliseconds(150));

        var e = await Assert.ThrowsAsync<HttpRequestException>(() => source.GetAsync(Url, default));

        Assert.Equal("Tempo esgotado ao baixar de exemplo.test.", e.Message);
    }

    [Theory]
    [InlineData("https://exemplo.test/outro/caminho", true)]
    [InlineData("https://EXEMPLO.test/x", true)]
    [InlineData("https://outro.test/lista.csv", false)]
    [InlineData("http://exemplo.test/lista.csv", false)]
    [InlineData("https://exemplo.test:8443/lista.csv", false)]
    public void An_answer_counts_only_when_it_came_from_the_host_asked(string final, bool expected)
    {
        var asked = new Uri("https://exemplo.test/lista.csv");
        Assert.Equal(expected, new HttpResult(200, [1], null, new Uri(final)).CameFrom(asked));
        Assert.True(new HttpResult(200, [1]).CameFrom(asked));
    }

    [Fact]
    public async Task A_cancel_while_the_body_is_read_stops_the_reading_and_stays_a_cancel()
    {
        var body = new ScriptedStream(Piece(1000), Piece(1000), Silence());
        using var cts = new CancellationTokenSource();
        var progress = new Inline(_ => cts.Cancel());   // the user cancels as soon as the first piece arrives

        var e = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Source(Always(() => Ok(body))).GetAsync(Url, progress, cts.Token));

        Assert.Equal(cts.Token, e.CancellationToken);
        Assert.Equal(1, body.Reads);   // the second piece was never taken
    }

    [Fact]
    public async Task A_connection_that_drops_in_the_middle_is_a_network_failure()
    {
        var body = new ScriptedStream(Piece(1000), _ => throw new IOException("conexão caiu (teste)"));
        var e = await Assert.ThrowsAsync<HttpRequestException>(() => Source(Always(() => Ok(body))).GetAsync(Url, default));
        Assert.Equal("A conexão com exemplo.test caiu no meio do download.", e.Message);
    }

    [Fact]
    public async Task A_body_announced_over_the_ceiling_is_refused_before_it_is_read()
    {
        var body = new ScriptedStream(Piece(60), Piece(60));
        var handler = Always(() =>
        {
            var response = Ok(body);
            response.Content.Headers.ContentLength = 120;
            return response;
        });
        await Assert.ThrowsAsync<HttpTooLargeException>(() => Source(handler).GetAsync(Url, 100, default));
        Assert.Equal(0, body.Reads);
    }

    [Fact]
    public async Task A_body_with_no_announced_size_is_counted_and_refused_when_it_passes_the_ceiling()
    {
        var body = new ScriptedStream(Piece(60), Piece(60), Piece(60));
        await Assert.ThrowsAsync<HttpTooLargeException>(() => Source(Always(() => Ok(body))).GetAsync(Url, 100, default));
        Assert.Equal(2, body.Reads);   // stopped at the piece that passed the ceiling: the third was never asked for
    }

    [Fact]
    public async Task A_body_exactly_at_the_ceiling_is_accepted_and_reported()
    {
        var body = new ScriptedStream(Piece(60), Piece(40));
        var seen = new List<long>();
        var result = await Source(Always(() => Ok(body))).GetAsync(Url, 100, default, new Inline(seen.Add));
        Assert.Equal(100, result.Body!.Length);
        Assert.Equal([60L, 100L], seen);
    }

    [Fact]
    public async Task Request_headers_go_out_and_the_etag_comes_back()
    {
        var handler = Always(() =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.NotModified);
            response.Headers.ETag = new EntityTagHeaderValue("\"e1\"", true);
            return response;
        });
        var headers = new Dictionary<string, string> { ["If-None-Match"] = "W/\"e1\"" };
        var result = await Source(handler).GetAsync(Url, headers, default);
        Assert.Equal(304, result.Status);
        Assert.Equal("W/\"e1\"", result.ETag);
        Assert.Equal("W/\"e1\"", handler.Seen[0].Headers.GetValues("If-None-Match").Single());
        Assert.StartsWith("PS2Kit/", handler.Seen[0].Headers.UserAgent.ToString());
    }

    [Fact]
    public async Task A_source_that_cannot_stream_still_refuses_a_body_over_the_ceiling()
    {
        IHttpSource fake = new Fakes.FakeHttpSource().Respond(Url.ToString(), 200, new byte[101]);
        await Assert.ThrowsAsync<HttpTooLargeException>(() => fake.GetAsync(Url, 100, default));
        Assert.Equal(101, (await fake.GetAsync(Url, 101, default)).Body!.Length);
    }

    /// <summary>HttpClient follows redirects by itself: the request of the response is the address that really answered.</summary>
    [Fact]
    public async Task The_result_tells_the_address_that_answered_after_redirects()
    {
        var elsewhere = new Uri("https://outro-lugar.test/arquivo.bin");
        var handler = new Handler((_, _, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent([1, 2]),
            RequestMessage = new HttpRequestMessage(HttpMethod.Get, elsewhere),
        }));
        var result = await Source(handler).GetAsync(Url, 100, default);
        Assert.Equal(elsewhere, result.FinalUri);

        var missing = new Handler((_, _, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound)
        {
            RequestMessage = new HttpRequestMessage(HttpMethod.Get, elsewhere),
        }));
        Assert.Equal(elsewhere, (await Source(missing).GetAsync(Url, default)).FinalUri);

        // Without redirects it is the address asked for.
        var plain = await Source(Always(() => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1]) })).GetAsync(Url, default);
        Assert.Equal(Url, plain.FinalUri);
    }

    /// <summary>Runs the callback on the reporting thread, so the order is the order of the reads.</summary>
    private sealed class Inline(Action<long> report) : IProgress<long>
    {
        public void Report(long value) => report(value);
    }
}
