using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Ids.Core.Model;

namespace Ids.Bridge.Tests;

public sealed class PriceTailsServerTests : IAsyncDisposable
{
    private readonly ConcurrentQueue<string> _asked = new();
    private Func<string, Quote?> _quote = s => s == ".FTSE" ? Fixtures.Ftse : null;
    private readonly PriceTailsServer _server;

    public PriceTailsServerTests()
    {
        _server = new PriceTailsServer((symbol, _) =>
        {
            _asked.Enqueue(symbol);
            return Task.FromResult(_quote(symbol));
        // 3 s, not the 500 ms a quiet run needs: cold test hosts starting together on a busy PC can hold
        // a client's next packet back for longer, and the server then answers 400
        }, IPAddress.Loopback, 0, culture: Fixtures.EnGb, readTimeout: TimeSpan.FromSeconds(3));
    }

    public async ValueTask DisposeAsync() => await _server.StopAsync();

    private async Task<string> Send(params string[] parts) => Encoding.ASCII.GetString(await SendBytes(parts.Select(Encoding.ASCII.GetBytes).ToArray()));

    private async Task<byte[]> SendBytes(params byte[][] parts)
    {
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, _server.Port);
        var stream = client.GetStream();
        foreach (var p in parts)
        {
            await stream.WriteAsync(p);
            await Task.Delay(50);
        }
        using var reply = new MemoryStream();
        await stream.CopyToAsync(reply).WaitAsync(TimeSpan.FromSeconds(10));
        return reply.ToArray();
    }

    private static string Post(string body) =>
        $"POST /cgi-bin/cod3.pl HTTP/1.0\r\nHost: 127.0.0.1\r\nContent-type: application/x-www-form-urlencoded\r\nContent-Length: {body.Length}\r\n\r\n{body}";

    [Fact]
    public async Task Server_answers_captured_request_with_formatter_output()
    {
        await _server.StartAsync(default);
        var reply = await SendBytes(Fixtures.Bytes("pricetails/request-ftse.http"));
        Assert.Equal(Fixtures.Bytes("pricetails/reply-ftse.http"), reply);
        Assert.Equal([".FTSE"], _asked);
    }

    [Fact]
    public async Task Unknown_symbol_gets_an_empty_page()
    {
        await _server.StartAsync(default);
        var reply = await Send(Post("exchange%3Dyahoo%5Feurope%26symbol%3DXYZ%2EL"));
        Assert.StartsWith("HTTP/1.0 200 OK\r\n", reply);
        Assert.EndsWith("\r\n\r\n<html><body></body></html>", reply);
        Assert.Equal(["XYZ.L"], _asked);
    }

    [Fact]
    public async Task A_normally_encoded_form_post_is_understood_too()
    {
        await _server.StartAsync(default);
        await Send(Post("exchange=yahoo_europe&symbol=%5EFTSE"));
        Assert.Equal(["^FTSE"], _asked);
    }

    [Fact]
    public async Task Request_split_across_packets_is_read_whole()
    {
        await _server.StartAsync(default);
        var request = Post("exchange%3Dyahoo%5Feurope%26symbol%3D%2EFTSE");
        var reply = await Send(request[..20], request[20..^10], request[^10..]);
        Assert.Contains("Last = 11050.00<br>", reply);
    }

    [Theory]
    [InlineData("GET / HTTP/1.0\r\n\r\n")]
    [InlineData("POST /cgi-bin/cod3.pl HTTP/1.0\r\n\r\n")]
    [InlineData("POST /cgi-bin/cod3.pl HTTP/1.0\r\nContent-Length: lots\r\n\r\n")]
    [InlineData("hello\r\n\r\n")]
    public async Task Malformed_requests_get_400_and_the_server_keeps_answering(string request)
    {
        await _server.StartAsync(default);
        Assert.StartsWith("HTTP/1.0 400 ", await Send(request));
        Assert.Contains("Last = 11050.00<br>", await Send(Post("symbol%3D%2EFTSE")));
    }

    [Fact]
    public async Task Oversized_request_is_refused()
    {
        await _server.StartAsync(default);
        Assert.StartsWith("HTTP/1.0 413 ", await Send("POST / HTTP/1.0\r\nContent-Length: 100000\r\n\r\n"));
        Assert.StartsWith("HTTP/1.0 413 ", await Send("POST / HTTP/1.0\r\nX: " + new string('a', 20_000) + "\r\n\r\n"));
    }

    [Fact]
    public async Task Silent_connection_is_dropped_and_does_not_block_others()
    {
        await _server.StartAsync(default);
        using var silent = new TcpClient();
        await silent.ConnectAsync(IPAddress.Loopback, _server.Port);

        Assert.Contains("Last = 11050.00<br>", await Send(Post("symbol%3D%2EFTSE")));

        var buffer = new byte[64];
        var read = await silent.GetStream().ReadAsync(buffer).AsTask().WaitAsync(TimeSpan.FromSeconds(15));
        Assert.Equal(0, read);
    }

    [Fact]
    public async Task Quote_errors_give_an_empty_page()
    {
        _quote = _ => throw new InvalidOperationException("boom");
        await _server.StartAsync(default);
        Assert.EndsWith("<html><body></body></html>", await Send(Post("symbol%3D%2EFTSE")));
    }

    [Fact]
    public async Task Stop_closes_the_port()
    {
        await _server.StartAsync(default);
        var port = _server.Port;
        await _server.StopAsync();
        using var client = new TcpClient();
        await Assert.ThrowsAnyAsync<SocketException>(() => client.ConnectAsync(IPAddress.Loopback, port));
    }
}
