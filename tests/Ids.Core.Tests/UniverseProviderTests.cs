using System.Net;
using Ids.Core.Store;
using Ids.Core.Universe;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace Ids.Core.Tests;

public sealed class UniverseProviderTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"universe-{Guid.NewGuid():N}");
    private readonly PriceStore _store;
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 4, 18, 0, 0, TimeSpan.Zero));
    private bool _wikipediaDown;
    private readonly FakeHandler _http;

    public UniverseProviderTests()
    {
        Directory.CreateDirectory(_dir);
        _store = new PriceStore(Path.Combine(_dir, "prices.db"));
        _http = new FakeHandler((req, _) =>
        {
            if (_wikipediaDown) return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            var page = req.RequestUri!.AbsolutePath.EndsWith("FTSE_100_Index") ? "FTSE_100_Index.html" : "FTSE_250_Index.html";
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Fixtures.Text(Path.Combine("wikipedia", page))) };
        }, _clock);
    }

    public void Dispose()
    {
        _store.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(_dir, true);
    }

    private UniverseProvider Provider() =>
        new(new HttpClient(_http), _store, Path.Combine(_dir, "etfs.txt"), _clock, NullLogger.Instance);

    [Fact]
    public async Task First_call_reads_wikipedia_and_the_etf_list()
    {
        var u = await Provider().GetAsync(CancellationToken.None);

        Assert.Equal(["^FTSE", "^FTMC"], u.Take(2).Select(e => e.Symbol));
        Assert.Contains(u, e => e.Symbol == "BARC.L" && e.Source == "FTSE100");
        Assert.Contains(u, e => e.Symbol == "FOUR.L" && e.Source == "FTSE250");
        Assert.Contains(u, e => e.Symbol == "ISF.L" && e.Kind == "ETF");
        Assert.Equal(2, _http.Requests.Count);
        Assert.All(_http.Requests, r => Assert.Equal("en.wikipedia.org", r.Url.Host));
        Assert.Equal(u.Count, u.Select(e => e.Symbol).Distinct().Count());
    }

    [Fact]
    public async Task Universe_refreshes_only_after_7_days()
    {
        await Provider().GetAsync(CancellationToken.None);
        _clock.Advance(TimeSpan.FromDays(6));
        await Provider().GetAsync(CancellationToken.None);
        Assert.Equal(2, _http.Requests.Count);

        _clock.Advance(TimeSpan.FromDays(1.5));
        await Provider().GetAsync(CancellationToken.None);
        Assert.Equal(4, _http.Requests.Count);
    }

    [Fact]
    public async Task Universe_keeps_last_list_when_wikipedia_fails()
    {
        var first = await Provider().GetAsync(CancellationToken.None);
        _clock.Advance(TimeSpan.FromDays(8));
        _wikipediaDown = true;

        var second = await Provider().GetAsync(CancellationToken.None);

        Assert.Equal(first.Select(e => e.Symbol), second.Select(e => e.Symbol));
        _wikipediaDown = false;
        int before = _http.Requests.Count;
        await Provider().GetAsync(CancellationToken.None);   // retried on the next call, not a week later
        Assert.Equal(before + 2, _http.Requests.Count);
    }

    [Fact]
    public async Task Leavers_stay_and_removed_etfs_go()
    {
        await Provider().GetAsync(CancellationToken.None);
        // a stock that left the index since the last refresh
        var last = _store.GetMeta("universe.last")!;
        _store.SetMeta("universe.last", last.Replace("\"BARC.L\"", "\"OLDCO.L\"").Replace("\"Barclays\"", "\"Old Co\""));
        File.WriteAllText(Path.Combine(_dir, "etfs.txt"), "VWRL.L, Vanguard FTSE All-World\n");
        _clock.Advance(TimeSpan.FromDays(8));

        var u = await Provider().GetAsync(CancellationToken.None);

        Assert.Contains(u, e => e.Symbol == "OLDCO.L");
        Assert.Contains(u, e => e.Symbol == "BARC.L");
        Assert.Equal(["VWRL.L"], u.Where(e => e.Kind == "ETF").Select(e => e.Symbol));
    }

    [Fact]
    public async Task First_run_without_wikipedia_still_returns_indices_and_etfs()
    {
        _wikipediaDown = true;
        var u = await Provider().GetAsync(CancellationToken.None);
        Assert.Equal(["^FTSE", "^FTMC"], u.Take(2).Select(e => e.Symbol));
        Assert.All(u.Skip(2), e => Assert.Equal("ETF", e.Kind));
    }
}
