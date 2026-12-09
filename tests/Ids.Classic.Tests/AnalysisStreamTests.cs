using System.Buffers.Binary;
using System.Text;
using Ids.Classic.Analyses;

namespace Ids.Classic.Tests;

/// <summary>Streams built here follow the layout in docs/spikes/S5-saved-analyses.md (no client data).</summary>
public class AnalysisStreamTests
{
    private sealed class Writer
    {
        private readonly List<byte> _b = new();
        public int Pos => _b.Count;
        public Writer U8(int v) { _b.Add((byte)v); return this; }
        public Writer U16(int v) { _b.Add((byte)v); _b.Add((byte)(v >> 8)); return this; }
        public Writer I32(int v) { var s = new byte[4]; BinaryPrimitives.WriteInt32LittleEndian(s, v); _b.AddRange(s); return this; }
        public Writer F64(double v) { var s = new byte[8]; BinaryPrimitives.WriteDoubleLittleEndian(s, v); _b.AddRange(s); return this; }
        public Writer Str(string s) { U8(s.Length); _b.AddRange(Encoding.ASCII.GetBytes(s)); return this; }
        public Writer List(int count) => U16(0xc8).U16(count).U16(8).U16(8);
        public Writer Prefix(int tag, double endDate = 0) => U8(tag).U8(0).U8(1).U8(1).U8(2).F64(endDate).U16(0);
        public byte[] Bytes => _b.ToArray();
    }

    /// <summary>A daily analysis: one anchor at 503 with a 24x1 angle, a percentage line and a retracement 628–835.25,
    /// a note at 29.2, and two settings objects.</summary>
    internal static (byte[] Stream, Dictionary<string, int> At) Sample(int anchorKind = 3)
    {
        var w = new Writer();
        var at = new Dictionary<string, int>();
        w.U16(300).U8(1).U16(200).U16(0).F64(37332).F64(25.0).U8(1);
        at["header price"] = w.Pos; w.F64(488.5);
        w.F64(37428).Str("LO,9999");
        w.List(4);
        w.Prefix(0xd4).U8(1);
        w.U8(0xcc).U8(0).U8(0).U8(anchorKind).F64(37155);
        at["anchor"] = w.Pos; w.F64(503);
        w.List(3);
        at["angle"] = w.Pos + 15; w.Prefix(0xca).I32(1).I32(24).U8(3);
        at["percent"] = w.Pos + 15; w.Prefix(0xcd).F64(12.5);
        w.Prefix(0xd6).F64(0.5);
        at["retrace1"] = w.Pos; w.F64(628);
        at["retrace2"] = w.Pos; w.F64(835.25);
        w.U8(1);
        w.U8(0);   // end of the anchor
        w.U8(0xd5).U8(0).F64(36712);
        at["note"] = w.Pos; w.F64(29.2);
        w.I32(0x7b).I32(0x15).U8(2).Str("Stop Loss 29.2").Str("G4");
        w.Prefix(0xd1);
        w.U8(0);   // end of the stream
        return (w.Bytes, at);
    }

    private static double F64(byte[] s, int at) => BinaryPrimitives.ReadDoubleLittleEndian(s.AsSpan(at));
    private static int I32(byte[] s, int at) => BinaryPrimitives.ReadInt32LittleEndian(s.AsSpan(at));

    [Fact]
    public void Prices_are_scaled_and_everything_else_is_kept()
    {
        var (s, at) = Sample();
        var r = AnalysisStream.Rescale(s, 0.7963m);
        Assert.NotNull(r);
        Assert.Equal(s.Length, r!.Length);
        Assert.Equal(488.5 * 0.7963, F64(r, at["header price"]), 9);
        Assert.Equal(503 * 0.7963, F64(r, at["anchor"]), 9);
        Assert.Equal(628 * 0.7963, F64(r, at["retrace1"]), 9);
        Assert.Equal(835.25 * 0.7963, F64(r, at["retrace2"]), 9);
        Assert.Equal(29.2 * 0.7963, F64(r, at["note"]), 9);
        Assert.Equal(12.5, F64(r, at["percent"]));          // a percentage is not a price
        Assert.Equal(25.0, F64(r, 15));                     // the chart's grid scale stays
        Assert.Equal("Stop Loss 29.2", Encoding.ASCII.GetString(r, r.Length - 33, 14));   // note text unchanged
    }

    [Fact]
    public void Angles_become_exact_fractions_over_ten_periods()
    {
        var (s, at) = Sample();
        var r = AnalysisStream.Rescale(s, 0.7963m)!;
        Assert.Equal(10, I32(r, at["angle"]));            // periods
        Assert.Equal(191, I32(r, at["angle"] + 4));       // 24 × 0.7963 × 10 = 191.1
    }

    [Fact]
    public void Only_the_scaled_values_differ()
    {
        var (s, at) = Sample();
        var r = AnalysisStream.Rescale(s, 2m)!;
        var changed = Enumerable.Range(0, s.Length).Where(i => s[i] != r[i]).ToList();
        var allowed = new[] { "header price", "anchor", "retrace1", "retrace2", "note" }
            .SelectMany(k => Enumerable.Range(at[k], 8)).Concat(Enumerable.Range(at["angle"], 8)).ToHashSet();
        Assert.All(changed, i => Assert.Contains(i, allowed));
    }

    [Fact]
    public void A_stream_that_does_not_decode_to_its_last_byte_is_refused()
    {
        var (s, _) = Sample();
        Assert.Null(AnalysisStream.Rescale([.. s, 0], 0.8m));     // extra byte
        Assert.Null(AnalysisStream.Rescale(s[..^5], 0.8m));       // cut short
        var unknown = (byte[])s.Clone();
        unknown[56] = 0xee;                                       // an object type not seen in any analysis
        Assert.Null(AnalysisStream.Rescale(unknown, 0.8m));
    }

    [Fact]
    public void Anchors_of_the_rare_untyped_kind_are_refused() =>
        Assert.Null(AnalysisStream.Rescale(Sample(anchorKind: 0).Stream, 0.8m));

    [Theory]
    [InlineData(24, 0.7963, 10, 191)]       // 24x1 → 191x10 (0.05% off)
    [InlineData(1, 0.1668, 1000, 167)]     // a fixed 10 would give 2x10, 20% steeper
    [InlineData(2, 0.1751, 100, 35)]
    [InlineData(-1, 0.1904, 100, -19)]
    [InlineData(1, 0.04, 100, 4)]          // never rounded to a flat line
    [InlineData(0, 0.5, 10, 0)]            // a flat line stays flat
    public void Angles_keep_their_slope_within_half_a_percent(int points, double ratio, int periods, int scaled)
    {
        var (s, at) = Sample();
        BinaryPrimitives.WriteInt32LittleEndian(s.AsSpan(at["angle"] + 4), points);
        var r = AnalysisStream.Rescale(s, (decimal)ratio)!;
        Assert.Equal((periods, scaled), (I32(r, at["angle"]), I32(r, at["angle"] + 4)));
    }

    [Fact]
    public void Decode_reads_every_object_of_the_sample()
    {
        var d = AnalysisStream.Decode(Sample().Stream);
        Assert.NotNull(d);
        Assert.Equal(1, d!.Period);
        Assert.Equal(488.5, d.ReferencePrice);
        Assert.Equal(AnalysisStream.FromDelphi(37332), d.DisplayUpto);
        var a = Assert.Single(d.Anchors);
        Assert.Equal((AnalysisStream.FromDelphi(37155), 503.0), (a.Date, a.Price));
        Assert.Equal(new AngleDrawing(1, 24, 3, null), Assert.Single(a.Angles));
        Assert.Equal(new PercentDrawing(12.5, null), Assert.Single(a.Percents));
        Assert.Equal(new RetraceDrawing(0.5, 628, 835.25), Assert.Single(a.Retraces));
        Assert.Empty(a.Cycles);
        var n = Assert.Single(d.Notes);
        Assert.Equal((AnalysisStream.FromDelphi(36712), 29.2), (n.Date, n.Price));
        Assert.Equal(["Stop Loss 29.2", "G4"], n.Lines);
    }

    [Fact]
    public void Decode_refuses_what_rescale_refuses()
    {
        Assert.Null(AnalysisStream.Decode(Sample(anchorKind: 0).Stream));
        Assert.Null(AnalysisStream.Decode([.. Sample().Stream, 0]));
    }

    [Fact]
    public void Delphi_dates_count_days_from_30_December_1899() =>
        Assert.Equal(new DateOnly(2001, 9, 21), AnalysisStream.FromDelphi(37155));

    [Fact]
    public void A_stream_holding_an_invalid_number_does_not_decode_but_still_rescales()
    {
        var (s, at) = Sample();
        BinaryPrimitives.WriteDoubleLittleEndian(s.AsSpan(at["percent"]), double.NaN);
        Assert.Null(AnalysisStream.Decode(s));
        Assert.NotNull(AnalysisStream.Rescale(s, 0.8m));   // fix B does not depend on the drawing's values
    }
}
