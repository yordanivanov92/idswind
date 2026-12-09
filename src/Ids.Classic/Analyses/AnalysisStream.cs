using System.Buffers.Binary;
using System.Text;

namespace Ids.Classic.Analyses;

/// <summary>
/// A saved analysis (Private.V20\Analysis.DB, field "Analysis Stream"), as decoded in spike S5: a header, a list of
/// objects (anchor points with their angles, percentage lines, time cycles and retracements; notes; settings), and a
/// closing 00. A stream that does not decode exactly to its last byte is refused by both <see cref="Rescale"/> and
/// <see cref="Decode"/>.
/// </summary>
public static class AnalysisStream
{
    /// <summary>After rescaling, an angle is stored as points per 10, 100, 1000 or 10000 times its periods: the first
    /// that keeps its slope within <see cref="AngleTolerance"/> (24x1 at 0.7963 → 191x10; 1x1 at 0.1668 → 167x1000).</summary>
    public static readonly int[] AngleMultipliers = [10, 100, 1000, 10000];
    public const double AngleTolerance = 0.005;

    private const int Prefix = 15;   // tag, 00, three style bytes, end-date double, two bytes
    private static readonly Dictionary<byte, int> AfterPrefix = new()
    {
        [0xd4] = 1, [0xd1] = 0, [0xda] = 1, [0xd2] = 1,   // settings objects
        [0xce] = 5,                                        // time cycle: int32, byte
        [0xca] = 9,                                        // Gann angle: int32 periods, int32 points, byte
        [0xcd] = 8,                                        // percentage line: double percent
        [0xd6] = 25,                                       // retracement: double ratio, double price, double price, byte
    };
    private static readonly Encoding Ansi = Encoding.Latin1;

    private sealed class FormatError : Exception;

    /// <summary>
    /// The stream for prices × <paramref name="ratio"/> (fix B, spike S5): the header's reference price, every anchor
    /// price, both prices of a retracement and a note's price are scaled; each Gann angle keeps its slope against the
    /// rescaled bars (<see cref="AngleMultipliers"/>). Dates, time cycles, percentages, the chart's scale and note
    /// texts are unchanged. Null when the stream does not decode completely or an angle cannot be kept.
    /// </summary>
    public static byte[]? Rescale(byte[] stream, decimal ratio)
    {
        try
        {
            var walk = Walk(stream);
            var r = (double)ratio;
            var result = (byte[])stream.Clone();
            var span = result.AsSpan();
            foreach (var at in walk.Prices)
                BinaryPrimitives.WriteDoubleLittleEndian(span[at..], BinaryPrimitives.ReadDoubleLittleEndian(span[at..]) * r);
            foreach (var at in walk.Angles)
            {
                int periods = BinaryPrimitives.ReadInt32LittleEndian(span[at..]);
                int points = BinaryPrimitives.ReadInt32LittleEndian(span[(at + 4)..]);
                var (k, scaled) = Angle(points, r);
                BinaryPrimitives.WriteInt32LittleEndian(span[at..], checked(periods * k));
                BinaryPrimitives.WriteInt32LittleEndian(span[(at + 4)..], scaled);
            }
            return result;
        }
        catch (Exception e) when (e is FormatError or ArgumentOutOfRangeException or IndexOutOfRangeException or OverflowException)
        {
            return null;
        }
    }

    /// <summary>The analysis's objects, for drawing elsewhere (IDS Charts); null when the stream does not decode.</summary>
    public static AnalysisDrawing? Decode(byte[] stream)
    {
        try
        {
            var d = Walk(stream).Drawing;
            // a number that is not a number cannot be drawn (or sent as JSON)
            var values = new[] { d.ReferencePrice }
                .Concat(d.Anchors.SelectMany(a => new[] { a.Price }.Concat(a.Percents.Select(p => p.Percent))
                    .Concat(a.Retraces.SelectMany(r => new[] { r.Ratio, r.From, r.To }))))
                .Concat(d.Notes.Select(n => n.Price));
            return values.All(double.IsFinite) ? d : null;
        }
        catch (Exception e) when (e is FormatError or ArgumentOutOfRangeException or IndexOutOfRangeException or OverflowException)
        {
            return null;
        }
    }

    /// <summary>A Delphi TDateTime's day (days since 30 Dec 1899).</summary>
    public static DateOnly FromDelphi(double days) =>
        double.IsFinite(days) && days is > -693593 and < 2958465 ? new DateOnly(1899, 12, 30).AddDays((int)Math.Floor(days)) : DateOnly.MinValue;

    private static (int Multiplier, int Points) Angle(int points, double r)
    {
        if (points == 0) return (AngleMultipliers[0], 0);
        foreach (var k in AngleMultipliers)
        {
            double exact = points * r * k;
            int rounded = checked((int)Math.Round(exact, MidpointRounding.AwayFromZero));
            if (rounded != 0 && Math.Abs(rounded - exact) <= Math.Abs(exact) * AngleTolerance) return (k, rounded);
        }
        throw new OverflowException("angle cannot be kept within tolerance");   // refused: the analysis is left alone
    }

    private sealed record WalkResult(List<int> Prices, List<int> Angles, AnalysisDrawing Drawing);

    private sealed class Walker(byte[] s)
    {
        public readonly List<int> Prices = [];
        public readonly List<int> Angles = [];
        public readonly List<AnchorDrawing> Anchors = [];
        public readonly List<NoteDrawing> Notes = [];
        private List<AngleDrawing>? _angles;
        private List<PercentDrawing>? _percents;
        private List<RetraceDrawing>? _retraces;
        private List<CycleDrawing>? _cycles;

        private double F64(int at) => BinaryPrimitives.ReadDoubleLittleEndian(s.AsSpan(at));
        private int I32(int at) => BinaryPrimitives.ReadInt32LittleEndian(s.AsSpan(at));
        private DateOnly? EndDate(int objectAt) => F64(objectAt + 5) is var d && d > 0 ? FromDelphi(d) : null;

        public int List(int p, bool top)
        {
            if (s[p] != 0xc8 || s[p + 1] != 0) throw new FormatError();
            int count = BinaryPrimitives.ReadInt16LittleEndian(s.AsSpan(p + 2));
            if (count < 0) throw new FormatError();
            p += 8;
            for (int i = 0; i < count; i++) p = Object(p, top);
            return p;
        }

        private int Object(int p, bool top)
        {
            byte tag = s[p];
            if (top && tag == 0xcc)
            {
                // anchor: cc 00 00 03, date, price, its own list, 00. The rare "cc 00 00 00" kind is not understood: refused.
                if (s[p + 1] != 0 || s[p + 2] != 0 || s[p + 3] != 3) throw new FormatError();
                Prices.Add(p + 12);
                (_angles, _percents, _retraces, _cycles) = ([], [], [], []);
                var date = FromDelphi(F64(p + 4));
                var price = F64(p + 12);
                p = List(p + 20, top: false);
                if (s[p] != 0) throw new FormatError();
                Anchors.Add(new AnchorDrawing(date, price, _angles, _percents, _retraces, _cycles));
                return p + 1;
            }
            if (top && tag == 0xd5)
            {
                // note: d5 00, date, price, int32, int32, n lines of Pascal strings
                if (s[p + 1] != 0) throw new FormatError();
                Prices.Add(p + 10);
                int q = p + 27;
                var lines = new List<string>();
                for (int n = s[p + 26]; n > 0; n--)
                {
                    int len = s[q];
                    if (q + 1 + len > s.Length) throw new FormatError();
                    lines.Add(Ansi.GetString(s, q + 1, len));
                    q += 1 + len;
                }
                Notes.Add(new NoteDrawing(FromDelphi(F64(p + 2)), F64(p + 10), lines));
                return q;
            }
            if (!AfterPrefix.TryGetValue(tag, out var extra) || s[p + 1] != 0) throw new FormatError();
            bool child = tag is 0xca or 0xcd or 0xce or 0xd6;
            if (child == top) throw new FormatError();   // angles etc. only under an anchor; settings only at the top
            int end = p + Prefix + extra;
            if (end > s.Length) throw new FormatError();
            switch (tag)
            {
                case 0xca:
                    Angles.Add(p + Prefix);
                    _angles!.Add(new AngleDrawing(I32(p + Prefix), I32(p + Prefix + 4), s[p + Prefix + 8], EndDate(p)));
                    break;
                case 0xcd:
                    _percents!.Add(new PercentDrawing(F64(p + Prefix), EndDate(p)));
                    break;
                case 0xce:
                    _cycles!.Add(new CycleDrawing(I32(p + Prefix), s[p + Prefix + 4]));
                    break;
                case 0xd6:
                    Prices.Add(p + Prefix + 8);
                    Prices.Add(p + Prefix + 16);
                    _retraces!.Add(new RetraceDrawing(F64(p + Prefix), F64(p + Prefix + 8), F64(p + Prefix + 16)));
                    break;
            }
            return end;
        }
    }

    private static WalkResult Walk(byte[] s)
    {
        if (s.Length < 42) throw new FormatError();
        var w = new Walker(s);
        w.Prices.Add(24);
        int p = w.List(41 + s[40], top: true);
        if (p != s.Length - 1 || s[p] != 0) throw new FormatError();
        var drawing = new AnalysisDrawing(s[2], BinaryPrimitives.ReadDoubleLittleEndian(s.AsSpan(24)),
            FromDelphi(BinaryPrimitives.ReadDoubleLittleEndian(s.AsSpan(7))), w.Anchors, w.Notes);
        return new WalkResult(w.Prices, w.Angles, drawing);
    }
}
