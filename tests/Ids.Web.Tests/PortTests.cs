using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json;

namespace Ids.Web.Tests;

/// <summary>Two Windows users on one PC: the second one's charts take the next free port.</summary>
public sealed class PortTests : IAsyncDisposable
{
    private readonly Site _site = new();
    public ValueTask DisposeAsync() => _site.DisposeAsync();

    private static int FreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    [Fact]
    public async Task A_port_in_use_is_skipped_and_the_instance_answers_with_its_id()
    {
        var taken = new TcpListener(IPAddress.Loopback, 0);   // another user's IDS Charts
        taken.Start();
        try
        {
            var busy = ((IPEndPoint)taken.LocalEndpoint).Port;
            var free = FreePort();
            var (app, port) = await IdsWebHost.StartOnFirstFreeAsync(
                new WebOptions(_site.StorePath, InstanceId: "me-123"), [busy, free], default);
            await using var _ = app;
            Assert.Equal(free, port);
            using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}/") };
            var who = await http.GetFromJsonAsync<JsonElement>("/api/instance");
            Assert.Equal("me-123", who.GetProperty("id").GetString());
        }
        finally { taken.Stop(); }
    }

    [Fact]
    public async Task Every_port_in_use_is_an_error()
    {
        var taken = new TcpListener(IPAddress.Loopback, 0);
        taken.Start();
        try
        {
            var busy = ((IPEndPoint)taken.LocalEndpoint).Port;
            await Assert.ThrowsAnyAsync<IOException>(() =>
                IdsWebHost.StartOnFirstFreeAsync(new WebOptions(_site.StorePath), [busy], default));
        }
        finally { taken.Stop(); }
    }
}
