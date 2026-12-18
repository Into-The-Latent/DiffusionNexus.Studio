using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using FluentAssertions;
using Xunit;
using Xunit.Abstractions;

namespace DiffusionNexus.Studio.Downloads.Tests;

/// <summary>
/// Review Focus 4 of #46 (review round 1), on the real transport: <see cref="SdkFileTransport"/> over the SDK's
/// DownloadResumableAsync against two local servers. The "Hugging Face" one answers every GET with a 302 to the "CDN" one
/// (another port: another server to the SDK and to HttpClient). The key reaches the first and never the second, also when a
/// refused part makes the SDK renew the link through the first host. From the reviewer's scratch test.
/// </summary>
[Collection(Support.LocalListenersCollection.Name)]
public sealed class SdkFileTransportRedirectTests(ITestOutputHelper output) : IDisposable
{
    private const long Length = 70L * 1024 * 1024; // above the SDK's 64 MB parts threshold
    private const string Token = "hf_fixturetokennotarealkey";

    private readonly string _root = Path.Combine(Path.GetTempPath(), $"dn-studio-redirect-{Guid.NewGuid():N}");
    private readonly ConcurrentQueue<string> _originAuth = new();
    private readonly ConcurrentQueue<string> _cdnAuth = new();
    private int _refusedOnce;

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static int FreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    private static byte At(long i) => (byte)((i * 7 + (i >> 11)) & 0xFF);

    private static async Task Serve(HttpListener listener, Func<HttpListenerContext, Task> handle)
    {
        while (listener.IsListening)
        {
            HttpListenerContext ctx;
            try { ctx = await listener.GetContextAsync(); }
            catch { return; }
            _ = Task.Run(async () =>
            {
                try { await handle(ctx); }
                catch { }
                finally { try { ctx.Response.Close(); } catch { } }
            });
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // the CDN refuses one part once: the SDK renews the link through the first host
    public async Task TheKey_NeverReachesTheHostTheRedirectLeadsTo(bool refuseAPartOnce)
    {
        Directory.CreateDirectory(_root);
        int p1 = FreePort(), p2 = FreePort();
        while (p2 == p1) p2 = FreePort();
        using var origin = new HttpListener();
        origin.Prefixes.Add($"http://localhost:{p1}/");
        using var cdn = new HttpListener();
        cdn.Prefixes.Add($"http://localhost:{p2}/");
        origin.Start();
        cdn.Start();

        _ = Serve(origin, ctx =>
        {
            _originAuth.Enqueue($"{ctx.Request.HttpMethod} {ctx.Request.Headers["Range"]} auth={ctx.Request.Headers["Authorization"] ?? "-"}");
            ctx.Response.StatusCode = 302;
            ctx.Response.RedirectLocation = $"http://localhost:{p2}/xet/blob?sig=1";
            return Task.CompletedTask;
        });

        _ = Serve(cdn, async ctx =>
        {
            var range = ctx.Request.Headers["Range"];
            _cdnAuth.Enqueue($"{ctx.Request.HttpMethod} {range} auth={ctx.Request.Headers["Authorization"] ?? "-"}");
            long from = 0, to = Length - 1;
            if (range is not null && range.StartsWith("bytes="))
            {
                var parts = range[6..].Split('-');
                from = long.Parse(parts[0]);
                if (parts[1].Length > 0) to = Math.Min(long.Parse(parts[1]), Length - 1);
                // The probe (the first part asked) is let through: refusing it only turns parts off. The next one is refused once.
                if (refuseAPartOnce && from > 0 && Interlocked.Increment(ref _refusedOnce) == 2)
                {
                    ctx.Response.StatusCode = 403;
                    return;
                }

                ctx.Response.StatusCode = 206;
                ctx.Response.AddHeader("Content-Range", $"bytes {from}-{to}/{Length}");
            }
            else
            {
                ctx.Response.StatusCode = 200;
            }

            ctx.Response.AddHeader("Accept-Ranges", "bytes");
            ctx.Response.AddHeader("ETag", "\"v1-strong\"");
            ctx.Response.AddHeader("Last-Modified", "Mon, 01 Dec 2026 00:00:00 GMT");
            ctx.Response.ContentLength64 = to - from + 1;
            if (ctx.Request.HttpMethod == "HEAD") return;

            var buffer = new byte[64 * 1024];
            for (var pos = from; pos <= to;)
            {
                var n = (int)Math.Min(buffer.Length, to - pos + 1);
                for (var i = 0; i < n; i++) buffer[i] = At(pos + i);
                await ctx.Response.OutputStream.WriteAsync(buffer.AsMemory(0, n));
                pos += n;
            }
        });

        var transport = new SdkFileTransport(
            new HttpClient(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(2) }) { Timeout = Timeout.InfiniteTimeSpan },
            (_, _) => Task.CompletedTask);
        var destination = Path.Combine(_root, "text_encoders", "qwen.safetensors");
        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(3));

        var result = await transport.FetchAsync(
            new TransportRequest($"http://localhost:{p1}/Comfy-Org/z/resolve/main/qwen.safetensors?download=true", destination, "qwen.safetensors", Token, null),
            new Progress<TransportProgress>(), cts.Token);

        origin.Stop();
        cdn.Stop();
        output.WriteLine($"outcome={result.Outcome} status={result.StatusCode} error={result.ErrorMessage}");
        output.WriteLine("origin saw:\n  " + string.Join("\n  ", _originAuth));
        output.WriteLine("cdn saw:\n  " + string.Join("\n  ", _cdnAuth));

        result.Outcome.Should().Be(TransportOutcome.Completed);
        _originAuth.Should().Contain(a => a.Contains($"Bearer {Token}"), "the first host gets the key");
        _cdnAuth.Should().NotContain(a => a.Contains(Token), "the CDN never gets the key");
        _cdnAuth.Count.Should().BeGreaterThan(2, "parts came over several connections");
        if (refuseAPartOnce) _originAuth.Count.Should().BeGreaterThan(1, "the refused part was renewed through the first host");
    }
}
