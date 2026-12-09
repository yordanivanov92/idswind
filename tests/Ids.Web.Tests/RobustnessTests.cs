using System.Net;
using System.Net.Http.Json;
using Ids.Classic.Db;
using Ids.Core.Model;
using Microsoft.Extensions.Logging;

namespace Ids.Web.Tests;

public sealed class RobustnessTests : IAsyncDisposable
{
    private readonly Site _site = new();
    public ValueTask DisposeAsync() => _site.DisposeAsync();

    private void Barclays()
    {
        using var store = _site.OpenStore();
        store.UpsertInstrument(new Instrument("BARC.L", "Barclays", "Stock", "GBp", "LO,0001", new DateOnly(2003, 9, 1), true));
        store.UpsertDailyBars("BARC.L", Site.Bars(new DateOnly(2003, 9, 1), new DateOnly(2003, 9, 30)));
    }

    [Fact]
    public async Task A_broken_ids_folder_leaves_the_store_prices_and_logs_why()
    {
        Barclays();
        _site.Ids.Broken = true;
        var http = await _site.StartAsync();
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("/api/instruments")).StatusCode);
        var bars = await http.GetFromJsonAsync<List<BarDto>>("/api/bars/BARC.L");
        Assert.Equal("2003-09-01", bars![0].Date);
        Assert.Empty((await http.GetFromJsonAsync<List<AnalysisDto>>("/api/analyses/BARC.L"))!);
        Assert.Contains(_site.Logged, l => l.Contains("IDS Charting's tables could not be read"));
    }

    [Fact]
    public async Task Requests_for_another_host_name_are_refused()
    {
        Barclays();
        var http = await _site.StartAsync();
        var rebound = new HttpRequestMessage(HttpMethod.Get, "/api/instruments");
        rebound.Headers.Host = "attacker.example";
        Assert.Equal(HttpStatusCode.BadRequest, (await http.SendAsync(rebound)).StatusCode);
        var local = new HttpRequestMessage(HttpMethod.Get, "/api/instruments");
        local.Headers.Host = $"localhost:{http.BaseAddress!.Port}";
        Assert.Equal(HttpStatusCode.OK, (await http.SendAsync(local)).StatusCode);
    }

    [Fact]
    public async Task A_missing_store_is_an_error_not_a_new_empty_store()
    {
        var missing = Path.Combine(_site.Dir, "typo", "prices.db");
        await Assert.ThrowsAsync<FileNotFoundException>(() =>
            IdsWebHost.StartAsync(new WebOptions(missing, Port: 0), default));
        Assert.False(File.Exists(missing));
    }

    [Fact]
    public void Analyses_and_folders_count_for_freshness()
    {
        var shared = Directory.CreateDirectory(Path.Combine(_site.Dir, "ids", "Shared")).FullName;
        var priv = Directory.CreateDirectory(Path.Combine(_site.Dir, "ids", "Private.V20")).FullName;
        File.WriteAllText(Path.Combine(shared, "History.DB"), "");
        File.WriteAllText(Path.Combine(priv, "Analysis.DB"), "");
        File.SetLastWriteTimeUtc(Path.Combine(shared, "History.DB"), new DateTime(2026, 12, 1));
        File.SetLastWriteTimeUtc(Path.Combine(priv, "Analysis.DB"), new DateTime(2026, 12, 9));
        Assert.Equal(new DateTime(2026, 12, 9), ClassicAccess.Stamp(Path.Combine(_site.Dir, "ids")));
    }
}
