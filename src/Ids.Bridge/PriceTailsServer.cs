using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Ids.Core.Model;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Ids.Bridge;

/// <summary>
/// Answers ReutersPriceServer.exe's "POST /cgi-bin/cod3.pl" on a private local port, the way the old
/// IDS web script did (docs/spikes/S3-price-tails.md). One request per connection (HTTP/1.0). The body is
/// the program's post data URL-encoded as a whole, so it is decoded before it is split into fields.
/// </summary>
public sealed class PriceTailsServer(Func<string, CancellationToken, Task<Quote?>> quoteFor, IPAddress bind, int port,
    ILogger? log = null, CultureInfo? culture = null, TimeSpan? readTimeout = null)
{
    public const int DefaultPort = 18731;
    public const int MaxHeaderBytes = 8192;
    public const int MaxBodyBytes = 4096;

    private readonly ILogger _log = log ?? NullLogger.Instance;
    private readonly TimeSpan _readTimeout = readTimeout ?? TimeSpan.FromSeconds(10);
    private readonly Lock _lock = new();
    private readonly HashSet<Task> _connections = new();
    private TcpListener? _listener;
    private CancellationTokenSource? _stop;
    private Task? _acceptLoop;

    /// <summary>The port listened on (useful when 0 was asked for).</summary>
    public int Port { get; private set; }

    /// <summary>Starts listening; throws SocketException if the port is taken.</summary>
    public Task StartAsync(CancellationToken ct)
    {
        var listener = new TcpListener(bind, port);
        if (OperatingSystem.IsWindows()) listener.ExclusiveAddressUse = true;
        listener.Start();
        _listener = listener;
        Port = ((IPEndPoint)listener.LocalEndpoint).Port;
        _stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _acceptLoop = AcceptLoopAsync(listener, _stop.Token);
        _log.LogInformation("Price Tails server listening on {Address}:{Port}", bind, Port);
        return Task.CompletedTask;
    }

    public async Task StopAsync()
    {
        if (_listener is null) return;
        _stop!.Cancel();
        _listener.Stop();
        _listener = null;
        await _acceptLoop!;
        Task[] open;
        lock (_lock) open = _connections.ToArray();
        await Task.WhenAll(open);
    }

    private async Task AcceptLoopAsync(TcpListener listener, CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(stop);
            }
            catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException || stop.IsCancellationRequested)
            {
                break;
            }
            catch (SocketException e)
            {
                _log.LogDebug("Price Tails: accept failed ({Reason})", e.Message);
                continue;
            }
            var t = HandleAsync(client, stop);
            lock (_lock) _connections.Add(t);
            _ = t.ContinueWith(done => { lock (_lock) _connections.Remove(done); }, TaskScheduler.Default);
        }
    }

    private async Task HandleAsync(TcpClient client, CancellationToken stop)
    {
        using (client)
        {
            try
            {
                var stream = client.GetStream();
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
                timeout.CancelAfter(_readTimeout);
                var (status, body) = await ReadRequestAsync(stream, timeout.Token);
                var reply = status switch
                {
                    200 => await ReplyAsync(body!, timeout.Token),
                    413 => PriceTailsFormatter.Response("413 Request Entity Too Large", PriceTailsFormatter.EmptyBody),
                    _ => PriceTailsFormatter.Response("400 Bad Request", PriceTailsFormatter.EmptyBody),
                };
                await stream.WriteAsync(reply, timeout.Token);
                await LingerAsync(client);
            }
            catch (Exception e) when (e is OperationCanceledException or IOException or SocketException or ObjectDisposedException)
            {
                // A silent or broken connection, or shutdown: just close it.
            }
        }
    }

    private async Task<byte[]> ReplyAsync(string body, CancellationToken ct)
    {
        var symbol = SymbolFromBody(body);
        Quote? q = null;
        if (symbol is not null)
        {
            try
            {
                q = await quoteFor(symbol, ct);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                _log.LogWarning("Price Tails: {Symbol} failed ({Reason})", symbol, e.Message);
            }
        }
        _log.LogDebug("Price Tails: {Symbol} -> {Last}", symbol, q?.Last.ToString(CultureInfo.InvariantCulture) ?? "nothing");
        return PriceTailsFormatter.Format(q, culture);
    }

    /// <summary>The "symbol" field of the post data. The program URL-encodes the whole string, '=' and
    /// '&amp;' included, so decoding once gives "exchange=yahoo_europe&amp;symbol=BARC.L"; an ordinary form
    /// post decodes to the same.</summary>
    internal static string? SymbolFromBody(string body)
    {
        foreach (var field in WebUtility.UrlDecode(body).Split('&'))
        {
            var eq = field.IndexOf('=');
            if (eq > 0 && field[..eq].Trim().Equals("symbol", StringComparison.OrdinalIgnoreCase)) return field[(eq + 1)..].Trim();
        }
        return null;
    }

    /// <summary>Reads one request: (200, body), (400, null) when malformed or not a POST with a length,
    /// (413, null) when too large.</summary>
    private static async Task<(int Status, string? Body)> ReadRequestAsync(NetworkStream s, CancellationToken ct)
    {
        var buf = new byte[MaxHeaderBytes + MaxBodyBytes];
        int n = 0, headerEnd;
        while ((headerEnd = buf.AsSpan(0, n).IndexOf("\r\n\r\n"u8)) < 0)
        {
            if (n >= MaxHeaderBytes) return (413, null);
            var r = await s.ReadAsync(buf.AsMemory(n, MaxHeaderBytes - n), ct);
            if (r == 0) return (400, null);
            n += r;
        }

        var lines = Encoding.Latin1.GetString(buf, 0, headerEnd).Split("\r\n");
        var start = lines[0].Split(' ');
        if (start.Length != 3 || start[0] != "POST" || !start[2].StartsWith("HTTP/", StringComparison.Ordinal)) return (400, null);
        int? length = null;
        foreach (var line in lines.Skip(1))
        {
            var colon = line.IndexOf(':');
            if (colon <= 0 || !line[..colon].Trim().Equals("Content-Length", StringComparison.OrdinalIgnoreCase)) continue;
            if (!int.TryParse(line[(colon + 1)..].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var l)) return (400, null);
            length = l;
        }
        if (length is null) return (400, null);
        if (length > MaxBodyBytes) return (413, null);

        var bodyStart = headerEnd + 4;
        var end = bodyStart + length.Value;
        while (n < end)
        {
            var r = await s.ReadAsync(buf.AsMemory(n, end - n), ct);
            if (r == 0) return (400, null);
            n += r;
        }
        return (200, Encoding.Latin1.GetString(buf, bodyStart, length.Value));
    }

    /// <summary>Closes our side, then reads off anything the client is still sending (briefly), so the
    /// close is not turned into a reset that could lose the reply.</summary>
    private static async Task LingerAsync(TcpClient client)
    {
        try
        {
            client.Client.Shutdown(SocketShutdown.Send);
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(1));
            var junk = new byte[4096];
            for (var total = 0; total < 64 * 1024;)
            {
                var r = await client.GetStream().ReadAsync(junk, cts.Token);
                if (r == 0) break;
                total += r;
            }
        }
        catch (Exception e) when (e is OperationCanceledException or IOException or SocketException or ObjectDisposedException)
        {
        }
    }
}
