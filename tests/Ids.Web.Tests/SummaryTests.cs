using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Ids.Core.Model;
using Ids.Core.Time;

namespace Ids.Web.Tests;

public sealed class SummaryTests : IAsyncDisposable
{
    private readonly Site _site = new();
    public ValueTask DisposeAsync() => _site.DisposeAsync();

    /// <summary>300 weekdays from 2025-01-01, close = 100 + i, high = close + 1, low = close - 1, volume 1000 (last day 3000).</summary>
    private static List<Bar> Rising(int n = 300)
    {
        var days = LondonCalendar.Weekdays(new DateOnly(2025, 1, 1), new DateOnly(2027, 1, 1)).Take(n).ToList();
        return days.Select((d, i) => new Bar(d, 100m + i, 101m + i, 99m + i, 100m + i, i == n - 1 ? 3000 : 1000)).ToList();
    }

    private static readonly Instrument Barc = new("BARC.L", "Barclays", "Stock", "GBp", "LO,0001", null, true);

    [Fact]
    public void Changes_highs_and_averages_from_a_known_series()
    {
        var bars = Rising();
        var r = Summary.For(Barc, "FTSE 100", bars);
        var last = bars[^1];
        Assert.Equal((last.Date, 399m), (r.Date!.Value, r.Close!.Value));
        Assert.Equal((399.0 / 398 - 1) * 100, r.Day!.Value, 9);
        Assert.Equal((399.0 / 394 - 1) * 100, r.Week!.Value, 9);
        Assert.Equal((399.0 / 378 - 1) * 100, r.Month!.Value, 9);
        Assert.Equal((399.0 / 147 - 1) * 100, r.Year!.Value, 9);                      // 252 bars back
        var lastOf2025 = bars.Last(b => b.Date.Year == 2025).Close!.Value;
        Assert.Equal((399.0 / (double)lastOf2025 - 1) * 100, r.Ytd!.Value, 9);
        var inYear = bars.Where(b => b.Date > last.Date.AddDays(-365)).ToList();
        Assert.Equal((inYear.Max(b => b.High), inYear.Min(b => b.Low)), (r.High52!.Value, r.Low52!.Value));
        Assert.Equal((399.0 / 400 - 1) * 100, r.FromHigh!.Value, 9);
        Assert.Equal(100, r.Rsi);                                                    // only rises
        Assert.Equal((399.0 / Enumerable.Range(250, 50).Average(i => 100.0 + i) - 1) * 100, r.VsSma50!.Value, 9);
        Assert.Equal((399.0 / Enumerable.Range(100, 200).Average(i => 100.0 + i) - 1) * 100, r.VsSma200!.Value, 9);
        Assert.Equal(3.0, r.VolumeRatio);
    }

    [Fact]
    public void Short_history_gives_nulls_not_wrong_numbers()
    {
        var r = Summary.For(Barc, "FTSE 100", Rising(60));
        Assert.Null(r.Year);
        Assert.Null(r.VsSma200);
        Assert.NotNull(r.VsSma50);
        Assert.NotNull(r.High52);    // what is there
        var none = Summary.For(Barc, "FTSE 100", []);
        Assert.Null(none.Close);
        Assert.Null(none.Day);
    }

    [Fact]
    public void The_52_week_range_ends_on_the_last_close()
    {
        var bars = Rising(60);
        bars.Add(new Bar(bars[^1].Date.AddDays(3), 500m, 900m, 100m, null, null));   // today, no close yet
        var r = Summary.For(Barc, "FTSE 100", bars);
        Assert.Equal((160m, 99m), (r.High52!.Value, r.Low52!.Value));
    }

    [Fact]
    public void Momentum_skips_the_last_month()
    {
        var bars = Rising(300);
        var r = Summary.For(Barc, "FTSE 100", bars);
        Assert.Equal(((double)bars[^22].Close!.Value / (double)bars[^253].Close!.Value - 1) * 100, r.Momentum!.Value, 9);
        Assert.Equal((378.0 / 147 - 1) * 100, r.Momentum!.Value, 9);
    }

    [Fact]
    public void Momentum_needs_253_closes()
    {
        Assert.Null(Summary.For(Barc, "FTSE 100", Rising(252)).Momentum);
        Assert.NotNull(Summary.For(Barc, "FTSE 100", Rising(253)).Momentum);
    }

    [Fact]
    public void New_high_when_today_tops_the_year()
    {
        var r = Summary.For(Barc, "FTSE 100", Rising(60));
        Assert.Equal((true, false), (r.NewHigh, r.NewLow));
    }

    [Fact]
    public void New_low_when_today_is_the_lowest()
    {
        var falling = Rising(60).Select((b, i) => b with { High = 300m - i, Low = 280m - i, Close = 290m - i, Open = 290m - i }).ToList();
        var r = Summary.For(Barc, "FTSE 100", falling);
        Assert.Equal((false, true), (r.NewHigh, r.NewLow));
    }

    [Fact]
    public void No_new_high_with_one_bar()
    {
        var r = Summary.For(Barc, "FTSE 100", Rising(1));
        Assert.Equal((false, false), (r.NewHigh, r.NewLow));
    }

    [Fact]
    public void Rsi_matches_wilder()
    {
        decimal[] closes = [44.34m, 44.09m, 44.15m, 43.61m, 44.33m, 44.83m, 45.10m, 45.42m, 45.84m, 46.08m, 45.89m, 46.03m, 45.61m, 46.28m, 46.28m];
        var days = LondonCalendar.Weekdays(new DateOnly(2026, 1, 1), new DateOnly(2026, 3, 1)).Take(closes.Length).ToList();
        var r = Summary.For(Barc, "FTSE 100", days.Select((d, i) => new Bar(d, closes[i], closes[i], closes[i], closes[i], null)).ToList());
        Assert.Equal(70.46, Math.Round(r.Rsi!.Value, 2));
        Assert.Null(r.VolumeRatio);
    }

    private void Universe(string? json)
    {
        using var store = _site.OpenStore();
        store.UpsertInstrument(new Instrument("^FTSE", "FTSE 100 Index", "Index", "GBP", "MS,0002", null, true));
        store.UpsertInstrument(new Instrument("BARC.L", "Barclays", "Stock", "GBp", "LO,0001", null, true));
        store.UpsertInstrument(new Instrument("HFD.L", "Halfords", "Stock", "GBp", null, null, true));
        store.UpsertInstrument(new Instrument("OLD.L", "Taken Over", "Stock", "GBp", null, null, true));
        store.UpsertInstrument(new Instrument("ISF.L", "iShares", "ETF", "GBp", null, null, true));
        if (json is not null) store.SetMeta("universe.last", json);
        store.UpsertDailyBars("BARC.L", Site.Bars(new DateOnly(2026, 1, 1), new DateOnly(2026, 3, 31)));
    }

    [Fact]
    public async Task Groups_follow_the_constituent_list()
    {
        Universe("""[{"Symbol":"BARC.L","Name":"Barclays","Kind":"Stock","Source":"FTSE100"},{"Symbol":"HFD.L","Name":"Halfords","Kind":"Stock","Source":"FTSE250"}]""");
        var http = await _site.StartAsync();
        var groups = (await http.GetFromJsonAsync<List<JsonElement>>("/api/instruments"))!
            .ToDictionary(i => i.GetProperty("symbol").GetString()!, i => i.GetProperty("group").GetString());
        Assert.Equal("Indices", groups["^FTSE"]);
        Assert.Equal("FTSE 100", groups["BARC.L"]);
        Assert.Equal("FTSE 250", groups["HFD.L"]);
        Assert.Equal("Other", groups["OLD.L"]);
        Assert.Equal("ETFs", groups["ISF.L"]);
    }

    [Fact]
    public async Task Without_a_constituent_list_stocks_are_other()
    {
        Universe(null);
        var http = await _site.StartAsync();
        var groups = (await http.GetFromJsonAsync<List<JsonElement>>("/api/instruments"))!
            .ToDictionary(i => i.GetProperty("symbol").GetString()!, i => i.GetProperty("group").GetString());
        Assert.Equal(("Other", "Indices", "ETFs"), (groups["BARC.L"], groups["^FTSE"], groups["ISF.L"]));
    }

    [Fact]
    public async Task Summary_endpoint_lists_every_instrument()
    {
        Universe("""[{"Symbol":"BARC.L","Name":"Barclays","Kind":"Stock","Source":"FTSE100"}]""");
        var http = await _site.StartAsync();
        var rows = (await http.GetFromJsonAsync<List<JsonElement>>("/api/summary"))!;
        Assert.Equal(5, rows.Count);
        var barc = rows.Single(r => r.GetProperty("symbol").GetString() == "BARC.L");
        Assert.Equal("FTSE 100", barc.GetProperty("group").GetString());
        Assert.Equal("2026-03-31", barc.GetProperty("date").GetString());
        Assert.Equal(JsonValueKind.Null, rows.Single(r => r.GetProperty("symbol").GetString() == "ISF.L").GetProperty("close").ValueKind);
    }

    [Fact]
    public async Task Summary_follows_revised_prices_and_group_changes_on_the_same_day()
    {
        Universe("""[{"Symbol":"BARC.L","Name":"Barclays","Kind":"Stock","Source":"FTSE100"}]""");
        var http = await _site.StartAsync();
        JsonElement Barc(List<JsonElement> rows) => rows.Single(r => r.GetProperty("symbol").GetString() == "BARC.L");
        var before = Barc((await http.GetFromJsonAsync<List<JsonElement>>("/api/summary"))!);
        using (var store = _site.OpenStore())   // the price service: a correction to the last day, and a relegation
        {
            store.UpsertDailyBars("BARC.L", [new DailyBar(new DateOnly(2026, 3, 31), 100, 120, 90, 777, 1000)]);
            store.SetMeta("universe.last", """[{"Symbol":"BARC.L","Name":"Barclays","Kind":"Stock","Source":"FTSE250"}]""");
        }
        var after = Barc((await http.GetFromJsonAsync<List<JsonElement>>("/api/summary"))!);
        Assert.NotEqual(777m, before.GetProperty("close").GetDecimal());
        Assert.Equal((777m, "FTSE 250"), (after.GetProperty("close").GetDecimal(), after.GetProperty("group").GetString()));
    }

    [Fact]
    public async Task Summary_leaves_out_instruments_no_longer_followed()
    {
        Universe(null);
        using (var store = _site.OpenStore())
            store.UpsertInstrument(new Instrument("GONE.L", "Delisted", "Stock", "GBp", null, null, false));
        var http = await _site.StartAsync();
        var rows = (await http.GetFromJsonAsync<List<JsonElement>>("/api/summary"))!;
        Assert.DoesNotContain(rows, r => r.GetProperty("symbol").GetString() == "GONE.L");
    }

    [Fact]
    public async Task Drawings_limit_counts_bytes()
    {
        Universe(null);
        var http = await _site.StartAsync();
        // 100,000 characters of 3-byte text: under 256 K characters, over 256 KB
        var body = "[\"" + new string('€', 100_000) + "\"]";
        var r = await http.PutAsync("/api/drawings/BARC.L", new StringContent(body, Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, r.StatusCode);
    }
}
