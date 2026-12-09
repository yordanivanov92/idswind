using System.Net;
using System.Net.Http.Json;
using System.Text;
using Ids.Core.Model;

namespace Ids.Web.Tests;

public sealed class DrawingsAndTodayTests : IAsyncDisposable
{
    private readonly Site _site = new();
    public ValueTask DisposeAsync() => _site.DisposeAsync();

    private void Barclays()
    {
        using var store = _site.OpenStore();
        store.UpsertInstrument(new Instrument("BARC.L", "Barclays", "Stock", "GBp", "LO,0001", new DateOnly(2003, 9, 1), true));
    }

    private static StringContent Json(string s) => new(s, Encoding.UTF8, "application/json");

    [Fact]
    public async Task Drawings_round_trip()
    {
        Barclays();
        var http = await _site.StartAsync();
        Assert.Equal("[]", await http.GetStringAsync("/api/drawings/BARC.L"));
        const string body = """[{"type":"fan","date":"2001-09-21","price":503,"scale":8}]""";
        Assert.Equal(HttpStatusCode.NoContent, (await http.PutAsync("/api/drawings/BARC.L", Json(body))).StatusCode);
        Assert.Equal(body, await http.GetStringAsync("/api/drawings/BARC.L"));
    }

    [Fact]
    public async Task Oversized_or_invalid_drawings_are_rejected_and_the_old_ones_kept()
    {
        Barclays();
        var http = await _site.StartAsync();
        await http.PutAsync("/api/drawings/BARC.L", Json("""[{"type":"line","price":500}]"""));
        var big = "[" + string.Join(",", Enumerable.Repeat("""{"type":"line","price":500}""", 12_000)) + "]";
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await http.PutAsync("/api/drawings/BARC.L", Json(big))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await http.PutAsync("/api/drawings/BARC.L", Json("not json"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await http.PutAsync("/api/drawings/BARC.L", Json("""{"not":"a list"}"""))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await http.PutAsync("/api/drawings/NOPE.L", Json("[]"))).StatusCode);
        Assert.Equal("""[{"type":"line","price":500}]""", await http.GetStringAsync("/api/drawings/BARC.L"));
    }

    [Fact]
    public async Task Today_is_204_when_the_quote_fails_or_is_not_today()
    {
        Barclays();
        int calls = 0;
        _site.LiveQuote = (s, _) => ++calls == 1
            ? throw new HttpRequestException("Yahoo down")
            : Task.FromResult<Quote?>(new Quote(s, 412, 415, 405, 408, DateTimeOffset.UtcNow.AddDays(-3)));
        var http = await _site.StartAsync();
        Assert.Equal(HttpStatusCode.NoContent, (await http.GetAsync("/api/today/BARC.L")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await http.GetAsync("/api/today/BARC.L")).StatusCode);
    }

    [Fact]
    public async Task Today_returns_the_live_bar()
    {
        Barclays();
        var now = DateTimeOffset.UtcNow;
        _site.LiveQuote = (s, _) => Task.FromResult<Quote?>(new Quote(s, 412, 415, 405, 408, now, 410, 123_000));
        var http = await _site.StartAsync();
        var bar = await http.GetFromJsonAsync<TodayDto>("/api/today/BARC.L");
        Assert.Equal((408m, 415m, 405m, 412m, 410m, 123_000L), (bar!.Open, bar.High, bar.Low, bar.Close, bar.PreviousClose, bar.Volume));
        Assert.Equal(Ids.Core.Time.LondonCalendar.ToLondonDate(now).ToString("yyyy-MM-dd"), bar.Date);
    }

    [Fact]
    public async Task Without_a_live_quote_today_is_204()
    {
        Barclays();
        var http = await _site.StartAsync();
        Assert.Equal(HttpStatusCode.NoContent, (await http.GetAsync("/api/today/BARC.L")).StatusCode);
    }

    private sealed record TodayDto(string Date, decimal? Open, decimal High, decimal Low, decimal Close, decimal? PreviousClose, long? Volume, string Time);
}
