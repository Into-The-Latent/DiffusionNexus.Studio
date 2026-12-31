using System.Net;
using System.Net.Sockets;
using DiffusionNexus.Studio.Electron.Services.Installs;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services.Installs;

/// <summary>Whether a program's page is there (#166), with a page of the test's own.</summary>
public sealed class LocalPagesTests
{
    [Fact]
    public async Task AnyAnswer_IsAPage_AndNobodyIsNone()
    {
        using var pages = new LocalPages();
        using var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();
        var address = $"http://127.0.0.1:{((IPEndPoint)server.LocalEndpoint).Port}";
        var answer = Task.Run(async () =>
        {
            using var client = await server.AcceptTcpClientAsync();
            var stream = client.GetStream();

            // To the empty line at its end: what is closed with something unread in it is reset, and the answer with it.
            using var request = new StreamReader(stream, leaveOpen: true);
            while (await request.ReadLineAsync() is { Length: > 0 })
            {
            }

            await stream.WriteAsync("HTTP/1.1 500 Not yet\r\nContent-Length: 0\r\n\r\n"u8.ToArray());
        });

        (await pages.AnswersAsync(address)).Should().BeTrue();
        await answer;
        server.Stop();
        (await pages.AnswersAsync(address)).Should().BeFalse();
        (await pages.AnswersAsync("nonsense")).Should().BeFalse();
    }

    // Windows tries a closed port for two seconds, at every opening of the page.
    [Fact]
    public async Task AnAddressNobodyListensAt_IsNotTried()
    {
        var tried = new Tries();
        using var pages = new LocalPages(tried);
        using var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();
        var address = $"http://127.0.0.1:{((IPEndPoint)server.LocalEndpoint).Port}";
        (await pages.AnswersAsync(address)).Should().BeTrue();
        server.Stop();
        (await pages.AnswersAsync(address)).Should().BeFalse();
        tried.Count.Should().Be(1);
    }

    private sealed class Tries : HttpMessageHandler
    {
        public int Count { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Count++;
            return Task.FromResult(new HttpResponseMessage());
        }
    }
}
