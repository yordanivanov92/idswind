using System.Net;
using System.Net.Http.Json;
using Ids.Core.Model;
using Ids.Core.Time;

namespace Ids.Web.Tests;

public sealed class PricesApiTests : IAsyncDisposable
{
    private readonly Site _site = new();
    public ValueTask DisposeAsync() => _site.DisposeAsync();

    private static readonly DateOnly StoreFirst = new(2003, 9, 1), StoreLast = new(2003, 12, 31);

    private void Barclays(bool written = true)
    {
        using var store = _site.OpenStore();
        store.UpsertInstrument(new Instrument("BARC.L", "Barclays", "Stock", "GBp", "LO,0001", StoreFirst, true));
        store.UpsertInstrument(new Instrument("^FTSE", "FTSE 100", "Index", "GBP", "MS,0002", StoreFirst, true));
        store.UpsertInstrument(new Instrument("ISF.L", "iShares Core FTSE 100", "ETF", "GBp", null, null, true));
        store.UpsertDailyBars("BARC.L", Site.Bars(StoreFirst, StoreLast));
        // IDS's own history: 2003 Jan to Aug, a repeated padding day on 3 Feb, then the store's days as written
        var old = LondonCalendar.Weekdays(new DateOnly(2003, 1, 1), StoreLast)
            .Select(d => new HighLow(d, 50 + d.DayNumber % 5, 60 + d.DayNumber % 5)).ToList();
        var i = old.FindIndex(p => p.Date == new DateOnly(2003, 2, 3));
        old[i] = old[i - 1] with { Date = old[i].Date };
        _site.Ids.Add("LO,0001", new DateOnly(2003, 1, 1), old, written ? new DateOnly(2026, 12, 4) : new DateOnly(2003, 10, 3));
    }

    [Fact]
    public async Task Instruments_are_found_by_name_or_symbol()
    {
        Barclays();
        var http = await _site.StartAsync();
        var byName = await http.GetFromJsonAsync<List<InstrumentDto>>("/api/instruments?q=barc");
        Assert.Equal(["BARC.L"], byName!.Select(i => i.Symbol));
        Assert.Equal(("2003-01-01", "2003-12-31"), (byName[0].First, byName[0].Last));
        var bySymbol = await http.GetFromJsonAsync<List<InstrumentDto>>("/api/instruments?q=isf");
        Assert.Equal(["ISF.L"], bySymbol!.Select(i => i.Symbol));
        Assert.Null(bySymbol[0].First);
        Assert.Equal(3, (await http.GetFromJsonAsync<List<InstrumentDto>>("/api/instruments"))!.Count);
    }

    [Fact]
    public async Task Old_ids_history_is_joined_before_the_store()
    {
        Barclays();
        var http = await _site.StartAsync();
        var bars = (await http.GetFromJsonAsync<List<BarDto>>("/api/bars/BARC.L?period=day"))!;
        Assert.Equal("2003-01-01", bars[0].Date);
        var old = bars.Single(b => b.Date == "2003-01-02");
        Assert.Equal((old.High + old.Low) / 2, old.Open);
        Assert.Equal(old.Open, old.Close);
        Assert.Null(old.Volume);
        Assert.DoesNotContain(bars, b => b.Date == "2003-02-03");          // IDS's padding day, a repeat of the day before
        Assert.Equal(1000, bars.Single(b => b.Date == "2003-09-01").Volume);  // the store from its first day
        Assert.Equal(bars.Select(b => b.Date).Distinct().Count(), bars.Count);
        Assert.Equal(bars.OrderBy(b => b.Date, StringComparer.Ordinal).Select(b => b.Date), bars.Select(b => b.Date));
    }

    [Fact]
    public async Task Original_ids_history_is_left_out_until_joined()
    {
        Barclays(written: false);
        var http = await _site.StartAsync();
        var bars = (await http.GetFromJsonAsync<List<BarDto>>("/api/bars/BARC.L"))!;
        Assert.Equal("2003-09-01", bars[0].Date);
    }

    [Fact]
    public async Task Daily_bars_leave_out_held_days_and_trim_bad_prints()
    {
        Barclays();
        using (var store = _site.OpenStore())
        {
            store.AddHeldDay("BARC.L", new DateOnly(2003, 11, 3), "test");
            var day = Site.Bars(new DateOnly(2003, 11, 5), new DateOnly(2003, 11, 5))[0];
            store.UpsertDailyBars("BARC.L", [day with { High = day.High * 3 }]);   // a bad print, far above the day's range
        }
        var http = await _site.StartAsync();
        var bars = (await http.GetFromJsonAsync<List<BarDto>>("/api/bars/BARC.L"))!;
        Assert.DoesNotContain(bars, b => b.Date == "2003-11-03");
        var trimmed = bars.Single(b => b.Date == "2003-11-05");
        Assert.True(trimmed.High <= Math.Max(trimmed.Open!.Value, trimmed.Close!.Value) * 1.06m);
    }

    [Fact]
    public async Task Weeks_and_months_aggregate_ohlcv()
    {
        Barclays(written: false);
        var http = await _site.StartAsync();
        var days = (await http.GetFromJsonAsync<List<BarDto>>("/api/bars/BARC.L?period=day"))!;
        var weeks = (await http.GetFromJsonAsync<List<BarDto>>("/api/bars/BARC.L?period=week"))!;
        var months = (await http.GetFromJsonAsync<List<BarDto>>("/api/bars/BARC.L?period=month"))!;
        var week = days.Where(d => string.CompareOrdinal(d.Date, "2003-09-08") >= 0 && string.CompareOrdinal(d.Date, "2003-09-12") <= 0).ToList();
        var w = weeks.Single(x => x.Date == "2003-09-08");
        Assert.Equal((week[0].Open, week.Max(d => d.High), week.Min(d => d.Low), week[^1].Close, week.Sum(d => d.Volume)),
            (w.Open, w.High, w.Low, w.Close, w.Volume));
        Assert.Equal(["2003-09-01", "2003-10-01", "2003-11-01", "2003-12-01"], months.Select(m => m.Date));
    }

    [Fact]
    public async Task No_bars_gives_an_empty_list()
    {
        Barclays();
        var http = await _site.StartAsync();
        Assert.Empty((await http.GetFromJsonAsync<List<BarDto>>("/api/bars/ISF.L"))!);
    }

    [Fact]
    public async Task Unknown_symbol_is_404()
    {
        Barclays();
        var http = await _site.StartAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync("/api/bars/NOPE.L")).StatusCode);
    }

    [Fact]
    public async Task The_page_is_served()
    {
        var http = await _site.StartAsync();
        var page = await http.GetStringAsync("/");
        Assert.Contains("IDS Charts", page);
    }
}
