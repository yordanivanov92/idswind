using Ids.Classic.Db;
using Ids.Classic.Mapping;
using Ids.Classic.Prices;
using Ids.Core.Model;
using Ids.Core.Providers;
using Ids.Core.Universe;
using Microsoft.Extensions.Logging.Abstractions;

namespace Ids.Classic.Tests;

public sealed class MappingBuilderTests
{
    private sealed class OverlapProvider : IPriceProvider
    {
        public Dictionary<string, List<DailyBar>> Bars { get; } = new();
        public int Calls { get; private set; }

        public Task<DailyHistory> GetDailyAsync(string symbol, DateOnly from, DateOnly to, CancellationToken ct)
        {
            Calls++;
            if (!Bars.TryGetValue(symbol, out var bars)) throw new ProviderException(symbol, "HTTP 404");
            return Task.FromResult(new DailyHistory(symbol, "GBp", bars.Where(b => b.Date >= from && b.Date <= to).ToList(), []));
        }

        public Task<IReadOnlyList<IntradayBar>> GetIntraday15mAsync(string symbol, CancellationToken ct) => throw new NotSupportedException();
        public Task<Quote> GetQuoteAsync(string symbol, CancellationToken ct) => throw new NotSupportedException();
    }

    private static FileClassicDatabase Db()
    {
        TestData.RequireData();
        return new FileClassicDatabase(TestData.Root);
    }

    /// <summary>Yahoo-like bars made from an IDS instrument's own Sep-Oct 2003 data, times a ratio.</summary>
    private static List<DailyBar> FromIds(IClassicDatabase db, string market, decimal ratio) =>
        ClassicLayout.ReadSeries(db.GetData(market)!, db.GetHistory(market)!)
            .Where(p => p.Date >= MappingBuilder.OverlapFrom && p.Date <= MappingBuilder.OverlapTo)
            .Select(p => new DailyBar(p.Date, null, p.High * ratio, p.Low * ratio, null, null)).ToList();

    private static UniverseEntry Stock(string symbol, string name) => new(symbol, name, "Stock", "FTSE100");

    [Theory]
    [InlineData("BARC.L", "Barclays", "LO,0001", "reuters")]
    [InlineData("^FTSE", "FTSE 100 Index", "MS,0002", "reuters")]
    [InlineData("^FTMC", "FTSE 250 Index", "MS,0441", "seed")]
    [InlineData("BT-A.L", "BT Group", "LO,0600", "reuters")]
    [InlineData("NWG.L", "NatWest Group", "LO,0265", "reuters")]
    [InlineData("AV.L", "Aviva", "LO,0197", "reuters")]
    [InlineData("IMB.L", "Imperial Brands", "LO,1573", "reuters")]
    [InlineData("XBARC.L", "Barclays Bank", "LO,0001", "title")]
    public void Finds_candidates(string symbol, string name, string key, string source)
    {
        using var db = Db();
        var c = new MappingBuilder(db, new OverlapProvider(), NullLogger.Instance).Candidates(Stock(symbol, name));
        Assert.Contains(c, x => x.IdsKey == key && x.Source == source);
    }

    [Fact]
    public void Title_search_skips_instruments_without_2003_overlap_data()
    {
        using var db = Db();
        var c = new MappingBuilder(db, new OverlapProvider(), NullLogger.Instance).Candidates(Stock("XAV.L", "Aviva"));
        Assert.Contains(c, x => x.IdsKey == "LO,0197");
        Assert.DoesNotContain(c, x => x.IdsKey == "LO,1926");   // Aviva Petroleum, last updated 2001
    }

    [Theory]
    [InlineData("EWI.L", "Edinburgh Investment Trust")]          // not Edinburgh Oil & Gas
    [InlineData("SAIN.L", "Scottish American Investment Company")] // not Scottish Power
    [InlineData("PAF.L", "Pan African Resources")]                 // not Pan Andean Resources
    public void Title_search_needs_every_word_of_the_name(string symbol, string name)
    {
        using var db = Db();
        Assert.Empty(new MappingBuilder(db, new OverlapProvider(), NullLogger.Instance).Candidates(Stock(symbol, name)));
    }

    [Fact]
    public async Task Consistent_overlap_links_with_the_median_ratio()
    {
        using var db = Db();
        var p = new OverlapProvider();
        p.Bars["BARC.L"] = FromIds(db, "LO,0001", 0.92m);

        var e = await new MappingBuilder(db, p, NullLogger.Instance).DecideAsync(Stock("BARC.L", "Barclays"), CancellationToken.None);

        Assert.Equal(("link", "LO,0001", 0.92m), (e.Decision, e.IdsKey, e.Ratio));
        Assert.StartsWith("Barclays = Barclays Bank PLC (TO); reuters", e.Note);
    }

    [Fact]
    public async Task Title_match_picks_the_candidate_whose_prices_agree()
    {
        using var db = Db();
        var p = new OverlapProvider();
        p.Bars["XIMP.L"] = FromIds(db, "LO,1573", 1m);   // Imperial Tobacco's prices; ICI (LO,0054) is the other "Imperial"

        var e = await new MappingBuilder(db, p, NullLogger.Instance).DecideAsync(Stock("XIMP.L", "Imperial"), CancellationToken.None);

        Assert.Equal(("link", "LO,1573"), (e.Decision, e.IdsKey));
        Assert.Contains("REVIEW", e.Note);   // title matches are flagged for the human review
    }

    [Fact]
    public async Task Inconsistent_overlap_or_no_2003_data_means_new()
    {
        using var db = Db();
        var p = new OverlapProvider();
        p.Bars["BARC.L"] = FromIds(db, "LO,0210", 1m);   // Tesco's prices under Barclays' symbol
        var b = new MappingBuilder(db, p, NullLogger.Instance);

        var wrong = await b.DecideAsync(Stock("BARC.L", "Barclays"), CancellationToken.None);
        var none = await b.DecideAsync(Stock("VOD.L", "Vodafone"), CancellationToken.None);

        Assert.Equal(("new", null), (wrong.Decision, wrong.IdsKey));
        Assert.Contains("LO,0001", wrong.Note);
        Assert.Contains("REVIEW: likely the same company", wrong.Note);   // the human decides
        Assert.Equal("new", none.Decision);
        Assert.Contains("HTTP 404", none.Note);
    }

    [Fact]
    public async Task Shell_plc_is_never_linked_to_Shell_Transport()
    {
        using var db = Db();
        var p = new OverlapProvider();
        p.Bars["SHEL.L"] = FromIds(db, "LO,0124", 1m);   // even with identical prices

        var e = await new MappingBuilder(db, p, NullLogger.Instance).DecideAsync(Stock("SHEL.L", "Shell"), CancellationToken.None);

        Assert.Equal(("new", null), (e.Decision, e.IdsKey));
        Assert.Contains("Shell Transport", e.Note);
    }

    [Fact]
    public async Task Build_never_links_one_ids_key_twice()
    {
        using var db = Db();
        var p = new OverlapProvider();
        p.Bars["BARC.L"] = FromIds(db, "LO,0001", 1m);
        p.Bars["BARCX.L"] = FromIds(db, "LO,0001", 0.5m);
        var universe = new[] { Stock("BARCX.L", "Barclays Bank"), Stock("BARC.L", "Barclays") };

        var entries = await new MappingBuilder(db, p, NullLogger.Instance).BuildAsync(universe, CancellationToken.None);

        Assert.Equal(["BARCX.L", "BARC.L"], entries.Select(e => e.Symbol));
        Assert.Equal("link", entries.Single(e => e.Symbol == "BARC.L").Decision);
        var loser = entries.Single(e => e.Symbol == "BARCX.L");
        Assert.Equal("new", loser.Decision);
        Assert.Contains("already linked to BARC.L", loser.Note);
    }

    [Fact]
    public async Task Reviewed_decisions_override_the_data()
    {
        using var db = Db();
        var p = new OverlapProvider();
        p.Bars["CLDN.L"] = FromIds(db, "LO,1667", 0.001m);   // consistent, but Yahoo's units break later

        var e = await new MappingBuilder(db, p, NullLogger.Instance).DecideAsync(Stock("CLDN.L", "Caledonia Investments"), CancellationToken.None);

        Assert.Equal(("new", null), (e.Decision, e.IdsKey));
        Assert.StartsWith("reviewed:", e.Note);
    }
}
