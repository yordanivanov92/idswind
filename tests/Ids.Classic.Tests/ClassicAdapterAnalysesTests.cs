using System.Buffers.Binary;
using Ids.Classic.Analyses;
using Ids.Classic.Db;
using Ids.Core.Model;
using Ids.Core.Time;
using Microsoft.Extensions.Logging.Abstractions;

namespace Ids.Classic.Tests;

/// <summary>Fix B (spike S5): saved analyses follow their instrument's old prices when those are scaled at the join.</summary>
public sealed class ClassicAdapterAnalysesTests
{
    private static readonly DateOnly Started = new(2003, 1, 1), OldLast = new(2003, 10, 3), StoreFirst = new(2003, 9, 1);
    private readonly FakeClassicDatabase _db = new();
    private readonly Dictionary<int, string> _record = new();

    private ClassicAdapter Adapter() => new(_db, NullLogger.Instance, analyses: new AnalysisRecord(_record.GetValueOrDefault, (w, v) => _record[w] = v));

    private static decimal Low(DateOnly d) => 460m + d.DayNumber % 7;

    private void AddBarclays() => _db.AddOriginal("LO,0001", "Barclays Bank PLC (TO)", Started,
        LondonCalendar.Weekdays(Started, OldLast).Select(d => new HighLow(d, Low(d), Low(d) + 10)).ToList());

    private static List<DailyBar> Store(decimal ratio) =>
        LondonCalendar.Weekdays(StoreFirst, new DateOnly(2003, 12, 31))
            .Select(d => new DailyBar(d, null, (Low(d) + 10) * ratio, Low(d) * ratio, null, null)).ToList();

    private static Instrument Linked() => new("BARC.L", "Barclays", "Stock", "GBp", "LO,0001", StoreFirst, true);

    private ClassicAnalysisRow AddAnalysis(int window, DateTime modified, byte[]? stream = null)
    {
        var row = new ClassicAnalysisRow(window, 21, "LO,0001", modified, stream ?? AnalysisStreamTests.Sample().Stream);
        _db.Analyses.Add(row);
        return row;
    }

    private double AnchorPrice(int window) =>
        BinaryPrimitives.ReadDoubleLittleEndian(_db.Analyses.Single(a => a.WindowNo == window).Stream.AsSpan(AnalysisStreamTests.Sample().At["anchor"]));

    [Fact]
    public void Saved_analyses_are_rescaled_when_old_prices_are()
    {
        AddBarclays();
        AddAnalysis(149, new DateTime(2002, 3, 16));
        Adapter().Apply(Linked(), Store(0.92m));
        Assert.Equal(503 * 0.92, AnchorPrice(149), 6);
        Assert.Equal(1, _db.AnalysisUpdates);
    }

    [Fact]
    public void Nothing_changes_when_old_prices_are_not_scaled()
    {
        AddBarclays();
        AddAnalysis(149, new DateTime(2002, 3, 16));
        Adapter().Apply(Linked(), Store(1m));
        Assert.Equal(503, AnchorPrice(149));
        Assert.Equal(0, _db.AnalysisUpdates);
    }

    [Fact]
    public void Analyses_saved_after_the_original_data_are_left_alone()
    {
        AddBarclays();
        AddAnalysis(900, new DateTime(2026, 12, 7));   // drawn on the new prices
        Adapter().Apply(Linked(), Store(0.92m));
        Assert.Equal(503, AnchorPrice(900));
    }

    [Fact]
    public void An_analysis_that_does_not_decode_is_left_alone()
    {
        AddBarclays();
        var odd = AnalysisStreamTests.Sample(anchorKind: 0).Stream;
        AddAnalysis(7, new DateTime(2001, 5, 1), odd);
        Adapter().Apply(Linked(), Store(0.92m));
        Assert.Equal(odd, _db.Analyses.Single().Stream);
        Assert.Equal(0, _db.AnalysisUpdates);
    }

    [Fact]
    public void An_interrupted_write_never_rescales_an_analysis_twice()
    {
        AddBarclays();
        AddAnalysis(149, new DateTime(2002, 3, 16));
        _db.FailUpdatePrices = true;   // the analyses are done, then the price write fails
        Assert.Throws<IOException>(() => Adapter().Apply(Linked(), Store(0.92m)));
        _db.FailUpdatePrices = false;
        Adapter().Apply(Linked(), Store(0.92m));   // the next run scales the old prices again
        Assert.Equal(503 * 0.92, AnchorPrice(149), 6);
        Assert.Equal(1, _db.AnalysisUpdates);
    }

    [Fact]
    public void Original_analyses_put_back_by_start_again_are_rescaled_again()
    {
        AddBarclays();
        var original = AddAnalysis(149, new DateTime(2002, 3, 16));
        Adapter().Apply(Linked(), Store(0.92m));

        // "start again from the original IDS data": original tables and analyses, the same record in the store
        _db.History.Clear(); _db.Data.Clear(); _db.Analyses.Clear();
        AddBarclays();
        _db.Analyses.Add(original);
        Adapter().Apply(Linked(), Store(0.92m));
        Assert.Equal(503 * 0.92, AnchorPrice(149), 6);
    }
}
