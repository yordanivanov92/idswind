using System.Net;
using Ids.Core.Model;
using Ids.Core.Providers;
using Microsoft.Extensions.Time.Testing;

namespace Ids.Core.Tests;

public class YahooProviderTests
{
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 4, 12, 0, 0, TimeSpan.Zero));
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private (YahooProvider P, FakeHandler H) Make(Func<HttpRequestMessage, int, HttpResponseMessage> respond, double minIntervalSeconds = 0)
    {
        var h = new FakeHandler(respond, _clock);
        return (new YahooProvider(new HttpClient(h), _clock, TimeSpan.FromSeconds(minIntervalSeconds)), h);
    }

    /// <summary>Runs a task that waits on the fake clock, advancing time until it completes.</summary>
    private async Task<T> Drive<T>(Task<T> task)
    {
        for (int i = 0; i < 10_000 && !task.IsCompleted; i++)
        {
            await Task.Delay(1, Ct);
            _clock.Advance(TimeSpan.FromMilliseconds(100));
        }
        return await task;
    }

    [Fact]
    public async Task Ftse_2003_matches_old_window()
    {
        var (p, h) = Make((_, _) => FakeHandler.Fixture("ftse-2003.json"));
        var hist = await p.GetDailyAsync("^FTSE", new(2003, 10, 1), new(2003, 10, 3), Ct);
        Assert.Equal(new[] { (4091.3m, 4169.2m), (4169.2m, 4209.1m), (4206.8m, 4285.4m) },
            hist.Bars.Select(b => (Math.Round(b.Low, 1), Math.Round(b.High, 1))));
        Assert.Equal(new DateOnly(2003, 10, 1), hist.Bars[0].Date);
        Assert.Equal("GBP", hist.Currency);
        var url = h.Requests.Single().Url.AbsoluteUri;
        Assert.Contains("/v8/finance/chart/%5EFTSE?", url);
        Assert.Contains("interval=1d", url);
        Assert.Contains("events=split", url);
        Assert.Contains("period1=1064966400", url); // 2003-10-01T00:00Z
        Assert.Contains("Mozilla/5.0", h.Requests.Single().UserAgent);
    }

    [Fact]
    public async Task Daily_timestamps_map_to_London_dates_across_DST()
    {
        var (p, _) = Make((_, _) => FakeHandler.Fixture("barc-dst.json"));
        var hist = await p.GetDailyAsync("BARC.L", new(2026, 3, 20), new(2026, 4, 2), Ct);
        Assert.Equal(new DateOnly[] { new(2026, 3, 20), new(2026, 3, 23), new(2026, 3, 24), new(2026, 3, 25), new(2026, 3, 26),
                                      new(2026, 3, 27), new(2026, 3, 30), new(2026, 3, 31), new(2026, 4, 1), new(2026, 4, 2) },
            hist.Bars.Select(b => b.Date));
    }

    [Fact]
    public async Task Null_bars_are_dropped_and_currency_read()
    {
        var (p, _) = Make((_, _) => FakeHandler.Fixture("barc-nullbar.json"));
        var hist = await p.GetDailyAsync("BARC.L", new(2026, 3, 20), new(2026, 4, 2), Ct);
        Assert.Equal(9, hist.Bars.Count);
        Assert.DoesNotContain(hist.Bars, b => b.Date == new DateOnly(2026, 3, 24));
        Assert.Equal("GBp", hist.Currency);
        Assert.All(hist.Bars, b => Assert.True(b.Low > 0 && b.High >= b.Low));
    }

    [Fact]
    public async Task Split_events_are_returned()
    {
        var (p, _) = Make((_, _) => FakeHandler.Fixture("aapl-split.json"));
        var hist = await p.GetDailyAsync("AAPL", new(2020, 8, 20), new(2020, 9, 4), Ct);
        Assert.Equal(new SplitEvent(new(2020, 8, 31), 4, 1), hist.Splits.Single());
    }

    [Fact]
    public async Task Unknown_symbol_throws_ProviderException()
    {
        var (p, h) = Make((_, _) => FakeHandler.Fixture("nosuch.json", HttpStatusCode.NotFound));
        var ex = await Assert.ThrowsAsync<ProviderException>(() => p.GetDailyAsync("NOSUCH.L", new(2026, 1, 1), new(2026, 1, 2), Ct));
        Assert.Equal("NOSUCH.L", ex.Symbol);
        Assert.Contains("No data found", ex.Reason);
        Assert.Single(h.Requests); // not retried
    }

    [Fact]
    public async Task Intraday_returns_15_minute_bars()
    {
        var (p, h) = Make((_, _) => FakeHandler.Fixture("barc-15m.json"));
        var bars = await p.GetIntraday15mAsync("BARC.L", Ct);
        Assert.Equal(152, bars.Count);
        Assert.Contains("range=5d", h.Requests.Single().Url.ToString());
        Assert.Contains("interval=15m", h.Requests.Single().Url.ToString());
        Assert.Equal(TimeSpan.FromMinutes(15), bars[1].Time - bars[0].Time);
    }

    [Fact]
    public async Task Quote_comes_from_chart_meta()
    {
        var (p, _) = Make((_, _) => FakeHandler.Fixture("barc-quote.json"));
        var q = await p.GetQuoteAsync("BARC.L", Ct);
        Assert.Equal(new Quote("BARC.L", 416.6m, 416.6m, 410.0m, 410.45m,
            DateTimeOffset.FromUnixTimeSeconds(1796383935), 415.05m, 5404180), q);
    }

    [Fact]
    public async Task Requests_are_spaced_by_min_interval()
    {
        var (p, h) = Make((_, _) => FakeHandler.Fixture("barc-quote.json"), minIntervalSeconds: 1);
        for (int i = 0; i < 3; i++) await Drive(p.GetQuoteAsync("BARC.L", Ct));
        Assert.Equal(3, h.Requests.Count);
        Assert.True(h.Requests[1].Time - h.Requests[0].Time >= TimeSpan.FromSeconds(1));
        Assert.True(h.Requests[2].Time - h.Requests[1].Time >= TimeSpan.FromSeconds(1));
    }

    [Fact]
    public async Task Retries_429_then_succeeds()
    {
        var (p, h) = Make((_, n) => n <= 2 ? FakeHandler.Json("{}", HttpStatusCode.TooManyRequests) : FakeHandler.Fixture("barc-quote.json"));
        var q = await Drive(p.GetQuoteAsync("BARC.L", Ct));
        Assert.Equal(416.6m, q.Last);
        Assert.Equal(3, h.Requests.Count);
        Assert.True(h.Requests[1].Time - h.Requests[0].Time >= TimeSpan.FromSeconds(2));
        Assert.True(h.Requests[2].Time - h.Requests[1].Time >= TimeSpan.FromSeconds(4));
    }

    [Fact]
    public async Task Gives_up_after_4_attempts()
    {
        var (p, h) = Make((_, _) => FakeHandler.Json("oops", HttpStatusCode.ServiceUnavailable));
        await Assert.ThrowsAsync<ProviderException>(() => Drive(p.GetQuoteAsync("BARC.L", Ct)));
        Assert.Equal(4, h.Requests.Count);
    }
}
