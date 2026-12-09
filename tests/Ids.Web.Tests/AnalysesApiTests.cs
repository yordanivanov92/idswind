using System.Net.Http.Json;
using Ids.Classic.Db;
using Ids.Core.Model;

namespace Ids.Web.Tests;

public sealed class AnalysesApiTests : IAsyncDisposable
{
    private readonly Site _site = new();
    public ValueTask DisposeAsync() => _site.DisposeAsync();

    [Fact]
    public async Task Analyses_lists_undecodable_ones_without_a_drawing()
    {
        using (var store = _site.OpenStore())
            store.UpsertInstrument(new Instrument("BARC.L", "Barclays", "Stock", "GBp", "LO,0001", new DateOnly(2003, 9, 1), true));
        _site.Ids.FolderNames[21] = "FTSE 100";
        _site.Ids.Analyses.Add(new ClassicAnalysisRow(149, 21, "LO,0001", new DateTime(2002, 3, 16), StreamBuilder.OneAnchor(37155, 503), "Daily Chart", "Barclays"));
        _site.Ids.Analyses.Add(new ClassicAnalysisRow(150, 21, "LO,0001", new DateTime(2001, 1, 31), StreamBuilder.OneAnchor(37155, 503, broken: true), null, null));
        _site.Ids.Analyses.Add(new ClassicAnalysisRow(151, 21, "LO,0002", new DateTime(2001, 1, 31), StreamBuilder.OneAnchor(37155, 9), null, null));
        var http = await _site.StartAsync();

        var list = (await http.GetFromJsonAsync<List<AnalysisDto>>("/api/analyses/BARC.L"))!;
        Assert.Equal([149, 150], list.Select(a => a.Window));
        var good = list[0];
        Assert.Equal(("FTSE 100", "Barclays", "Daily Chart", "2002-03-16"), (good.Folder, good.Title, good.Description, good.Saved));
        var anchor = Assert.Single(good.Drawing!.Anchors);
        Assert.Equal((new DateOnly(2001, 9, 21), 503.0, 24), (anchor.Date, anchor.Price, anchor.Angles[0].Points));
        Assert.Null(list[1].Drawing);
    }

    [Fact]
    public async Task An_instrument_without_an_ids_key_has_no_analyses()
    {
        using (var store = _site.OpenStore())
            store.UpsertInstrument(new Instrument("ISF.L", "iShares", "ETF", "GBp", null, null, true));
        var http = await _site.StartAsync();
        Assert.Empty((await http.GetFromJsonAsync<List<AnalysisDto>>("/api/analyses/ISF.L"))!);
    }
}
