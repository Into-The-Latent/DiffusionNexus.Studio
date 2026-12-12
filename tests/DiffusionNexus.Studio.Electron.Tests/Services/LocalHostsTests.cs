using System.Net;
using DiffusionNexus.Studio.Electron.Services;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services;

/// <summary>
/// Final review E5: the local server answers only to the loopback names Studio's windows load. A real Kestrel on a free
/// loopback port, built as Program.cs builds it (the full builder, whose defaults include host filtering), with the same
/// <see cref="LocalHosts.AnswerOnlyLocalHosts"/> call.
/// </summary>
public class LocalHostsTests
{
    [Theory]
    [InlineData("localhost")]
    [InlineData("127.0.0.1")]
    [InlineData("[::1]")]
    public async Task ALocalHostName_IsServed(string host)
    {
        await using var server = await LoopbackServer.StartAsync();

        using var response = await server.GetAsync($"{host}:{server.Port}");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync()).Should().Be("pong");
    }

    [Theory]
    [InlineData("evil.example")]
    [InlineData("evil.example:80")]
    [InlineData("localhost.evil.example")]
    [InlineData("0.0.0.0")]
    public async Task AnyOtherHostName_Gets400(string host)
    {
        await using var server = await LoopbackServer.StartAsync();

        using var response = await server.GetAsync(host);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    /// <summary>A minimal app on Kestrel at a free loopback port, with one route.</summary>
    private sealed class LoopbackServer : IAsyncDisposable
    {
        private readonly WebApplication _app;
        private readonly HttpClient _client;

        private LoopbackServer(WebApplication app, HttpClient client, int port)
        {
            _app = app;
            _client = client;
            Port = port;
        }

        public int Port { get; }

        public static async Task<LoopbackServer> StartAsync()
        {
            var builder = WebApplication.CreateBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.AnswerOnlyLocalHosts();

            var app = builder.Build();
            app.MapGet("/ping", () => "pong");
            await app.StartAsync();

            var address = new Uri(app.Urls.First());
            var client = new HttpClient { BaseAddress = address };
            return new LoopbackServer(app, client, address.Port);
        }

        /// <summary>GET /ping with the given Host header; the connection still goes to 127.0.0.1.</summary>
        public Task<HttpResponseMessage> GetAsync(string host)
        {
            var request = new HttpRequestMessage(HttpMethod.Get, "/ping");
            request.Headers.Host = host;
            return _client.SendAsync(request);
        }

        public async ValueTask DisposeAsync()
        {
            _client.Dispose();
            await _app.StopAsync();
            await _app.DisposeAsync();
        }
    }
}
