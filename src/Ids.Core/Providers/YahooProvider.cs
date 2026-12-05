using System.Globalization;
using System.Net;
using System.Text.Json;
using Ids.Core.Model;
using Ids.Core.Time;

namespace Ids.Core.Providers;

/// <summary>
/// Yahoo Finance chart API (unofficial, free, ~15 min delayed). Requests are serialised and spaced
/// by <c>minInterval</c>; 429/5xx/timeouts are retried up to 4 attempts with 2 s, 4 s, 8 s back-off.
/// </summary>
public sealed class YahooProvider(HttpClient http, TimeProvider clock, TimeSpan minInterval) : IPriceProvider
{
    public const string BaseUrl = "https://query1.finance.yahoo.com/v8/finance/chart/";
    public const string UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64)";
    private const int MaxAttempts = 4;

    private readonly SemaphoreSlim _gate = new(1, 1);
    private DateTimeOffset? _lastRequest;

    public async Task<DailyHistory> GetDailyAsync(string symbol, DateOnly from, DateOnly to, CancellationToken ct)
    {
        long p1 = Unix(from), p2 = Unix(to.AddDays(1));
        using var doc = await GetChartAsync(symbol,
            $"period1={p1}&period2={p2}&interval=1d&events=split&includePrePost=false", ct);
        var result = doc.RootElement.GetProperty("chart").GetProperty("result")[0];
        string currency = result.GetProperty("meta").TryGetProperty("currency", out var c) ? c.GetString() ?? "" : "";

        var bars = new SortedDictionary<DateOnly, DailyBar>();
        foreach (var (t, q) in Rows(result))
        {
            if (q.Low is not { } low || q.High is not { } high) continue;
            var date = LondonCalendar.ToLondonDate(t);
            if (date < from || date > to) continue;
            bars[date] = new DailyBar(date, q.Open, high, low, q.Close, q.Volume);
        }

        var splits = new List<SplitEvent>();
        if (result.TryGetProperty("events", out var ev) && ev.TryGetProperty("splits", out var sp))
            foreach (var s in sp.EnumerateObject())
                splits.Add(new SplitEvent(
                    LondonCalendar.ToLondonDate(DateTimeOffset.FromUnixTimeSeconds(s.Value.GetProperty("date").GetInt64())),
                    Dec(s.Value.GetProperty("numerator")), Dec(s.Value.GetProperty("denominator"))));

        return new DailyHistory(symbol, currency, bars.Values.ToList(), splits.OrderBy(s => s.Date).ToList());
    }

    public async Task<IReadOnlyList<IntradayBar>> GetIntraday15mAsync(string symbol, CancellationToken ct)
    {
        using var doc = await GetChartAsync(symbol, "range=5d&interval=15m&includePrePost=false", ct);
        return IntradayBars(doc.RootElement.GetProperty("chart").GetProperty("result")[0]);
    }

    public async Task<Quote> GetQuoteAsync(string symbol, CancellationToken ct)
    {
        using var doc = await GetChartAsync(symbol, "range=1d&interval=15m&includePrePost=false", ct);
        var result = doc.RootElement.GetProperty("chart").GetProperty("result")[0];
        var meta = result.GetProperty("meta");
        decimal? Field(string name) =>
            meta.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? Dec(v) : null;

        var last = Field("regularMarketPrice") ?? throw new ProviderException(symbol, "quote has no price");
        var time = meta.TryGetProperty("regularMarketTime", out var rt) && rt.ValueKind == JsonValueKind.Number
            ? DateTimeOffset.FromUnixTimeSeconds(rt.GetInt64()) : clock.GetUtcNow();
        var bars = IntradayBars(result);
        var sessionDate = LondonCalendar.ToLondonDate(time);
        decimal? open = bars.FirstOrDefault(b => LondonCalendar.ToLondonDate(b.Time) == sessionDate)?.Open;
        long? volume = Field("regularMarketVolume") is { } v ? (long)v : null;
        return new Quote(symbol, last, Field("regularMarketDayHigh") ?? last, Field("regularMarketDayLow") ?? last, open, time,
            Field("previousClose") ?? Field("chartPreviousClose"), volume);
    }

    private static List<IntradayBar> IntradayBars(JsonElement result)
    {
        var list = new List<IntradayBar>();
        foreach (var (t, q) in Rows(result))
            if (q is { Open: { } o, High: { } h, Low: { } l, Close: { } c })
                list.Add(new IntradayBar(t, o, h, l, c));
        return list;
    }

    private readonly record struct Ohlcv(decimal? Open, decimal? High, decimal? Low, decimal? Close, long? Volume);

    private static IEnumerable<(DateTimeOffset, Ohlcv)> Rows(JsonElement result)
    {
        if (!result.TryGetProperty("timestamp", out var ts) || ts.ValueKind != JsonValueKind.Array) yield break;
        var quote = result.GetProperty("indicators").GetProperty("quote")[0];
        decimal? At(string name, int i) =>
            quote.TryGetProperty(name, out var arr) && i < arr.GetArrayLength() && arr[i].ValueKind == JsonValueKind.Number
                ? Dec(arr[i]) : null;
        for (int i = 0; i < ts.GetArrayLength(); i++)
        {
            long? vol = At("volume", i) is { } v ? (long)v : null;
            yield return (DateTimeOffset.FromUnixTimeSeconds(ts[i].GetInt64()),
                new Ohlcv(At("open", i), At("high", i), At("low", i), At("close", i), vol));
        }
    }

    /// <summary>Yahoo sends float32-ish doubles; keep the classic resolution of 4 decimal places.</summary>
    private static decimal Dec(JsonElement e) => Math.Round((decimal)e.GetDouble(), 4, MidpointRounding.AwayFromZero);

    private static long Unix(DateOnly d) => new DateTimeOffset(d.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero).ToUnixTimeSeconds();

    private async Task<JsonDocument> GetChartAsync(string symbol, string query, CancellationToken ct)
    {
        var url = $"{BaseUrl}{Uri.EscapeDataString(symbol)}?{query}";
        await _gate.WaitAsync(ct);
        try
        {
            string lastError = "no attempt";
            for (int attempt = 1; attempt <= MaxAttempts; attempt++)
            {
                if (attempt > 1)
                    await Task.Delay(TimeSpan.FromSeconds(Math.Pow(2, attempt - 1)), clock, ct);
                await ThrottleAsync(ct);
                try
                {
                    using var req = new HttpRequestMessage(HttpMethod.Get, url);
                    req.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
                    using var resp = await http.SendAsync(req, ct);
                    var body = await resp.Content.ReadAsStringAsync(ct);
                    if (resp.IsSuccessStatusCode) return Parse(symbol, body);
                    lastError = $"HTTP {(int)resp.StatusCode} {ErrorText(body)}".TrimEnd();
                    if (!IsTransient(resp.StatusCode))
                        throw new ProviderException(symbol, lastError, notFound: resp.StatusCode == HttpStatusCode.NotFound);
                }
                catch (HttpRequestException e) { lastError = e.Message; }
                catch (TaskCanceledException) when (!ct.IsCancellationRequested) { lastError = "timeout"; }
            }
            throw new ProviderException(symbol, $"gave up after {MaxAttempts} attempts: {lastError}");
        }
        finally { _gate.Release(); }
    }

    private async Task ThrottleAsync(CancellationToken ct)
    {
        if (_lastRequest is { } last)
        {
            var wait = last + minInterval - clock.GetUtcNow();
            if (wait > TimeSpan.Zero) await Task.Delay(wait, clock, ct);
        }
        _lastRequest = clock.GetUtcNow();
    }

    private static bool IsTransient(HttpStatusCode code) =>
        code is HttpStatusCode.TooManyRequests or HttpStatusCode.RequestTimeout || (int)code >= 500;

    private static JsonDocument Parse(string symbol, string body)
    {
        JsonDocument doc;
        try { doc = JsonDocument.Parse(body); }
        catch (JsonException e) { throw new ProviderException(symbol, "invalid JSON: " + e.Message); }
        var chart = doc.RootElement.TryGetProperty("chart", out var c) ? c : default;
        if (chart.ValueKind != JsonValueKind.Object || !chart.TryGetProperty("result", out var r)
            || r.ValueKind != JsonValueKind.Array || r.GetArrayLength() == 0)
        {
            doc.Dispose();
            throw new ProviderException(symbol, ErrorText(body) is { Length: > 0 } t ? t : "empty result");
        }
        return doc;
    }

    private static string ErrorText(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            var err = doc.RootElement.GetProperty("chart").GetProperty("error");
            return string.Create(CultureInfo.InvariantCulture,
                $"{err.GetProperty("code").GetString()}: {err.GetProperty("description").GetString()}");
        }
        catch (Exception) { return ""; }
    }
}
