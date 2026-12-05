using System.Buffers.Binary;

namespace Ids.Classic.Analyses;

/// <summary>
/// A saved analysis (Private.V20\Analysis.DB, field "Analysis Stream"), as decoded in spike S5: a header, a list of
/// objects (anchor points with their angles, percentage lines, time cycles and retracements; notes; settings), and a
/// closing 00. Only what rescaling needs is read; a stream that does not decode exactly to its last byte is refused.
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

    private sealed class FormatError : Exception;

    /// <summary>
    /// The stream for prices × <paramref name="ratio"/> (fix B, spike S5): the header's reference price, every anchor
    /// price, both prices of a retracement and a note's price are scaled; each Gann angle is stored as points × ratio
    /// over ten periods, so it keeps its place against the rescaled bars. Dates, time cycles, percentages, the chart's
    /// scale and note texts are unchanged. Null when the stream does not decode completely.
    /// </summary>
    public static byte[]? Rescale(byte[] stream, decimal ratio)
    {
        try
        {
            var (prices, angles) = Locate(stream);
            var r = (double)ratio;
            var result = (byte[])stream.Clone();
            var span = result.AsSpan();
            foreach (var at in prices)
                BinaryPrimitives.WriteDoubleLittleEndian(span[at..], BinaryPrimitives.ReadDoubleLittleEndian(span[at..]) * r);
            foreach (var at in angles)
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

    /// <summary>The offsets of every price double and of every angle's (periods, points) pair.</summary>
    private static (List<int> Prices, List<int> Angles) Locate(byte[] s)
    {
        var prices = new List<int> { 24 };
        var angles = new List<int>();
        if (s.Length < 42) throw new FormatError();
        int p = 41 + s[40];
        p = List(s, p, top: true, prices, angles);
        if (p != s.Length - 1 || s[p] != 0) throw new FormatError();
        return (prices, angles);
    }

    private static int List(byte[] s, int p, bool top, List<int> prices, List<int> angles)
    {
        if (s[p] != 0xc8 || s[p + 1] != 0) throw new FormatError();
        int count = BinaryPrimitives.ReadInt16LittleEndian(s.AsSpan(p + 2));
        if (count < 0) throw new FormatError();
        p += 8;
        for (int i = 0; i < count; i++) p = Object(s, p, top, prices, angles);
        return p;
    }

    private static int Object(byte[] s, int p, bool top, List<int> prices, List<int> angles)
    {
        byte tag = s[p];
        if (top && tag == 0xcc)
        {
            // anchor: cc 00 00 03, date, price, its own list, 00. The rare "cc 00 00 00" kind is not understood: refused.
            if (s[p + 1] != 0 || s[p + 2] != 0 || s[p + 3] != 3) throw new FormatError();
            prices.Add(p + 12);
            p = List(s, p + 20, top: false, prices, angles);
            if (s[p] != 0) throw new FormatError();
            return p + 1;
        }
        if (top && tag == 0xd5)
        {
            // note: d5 00, date, price, int32, int32, n lines of Pascal strings
            if (s[p + 1] != 0) throw new FormatError();
            prices.Add(p + 10);
            int q = p + 27;
            for (int lines = s[p + 26]; lines > 0; lines--) q += 1 + s[q];
            if (q > s.Length) throw new FormatError();
            return q;
        }
        if (!AfterPrefix.TryGetValue(tag, out var extra) || s[p + 1] != 0) throw new FormatError();
        bool child = tag is 0xca or 0xcd or 0xce or 0xd6;
        if (child == top) throw new FormatError();   // angles etc. only under an anchor; settings only at the top
        if (tag == 0xca) angles.Add(p + Prefix);
        if (tag == 0xd6) { prices.Add(p + Prefix + 8); prices.Add(p + Prefix + 16); }
        int end = p + Prefix + extra;
        if (end > s.Length) throw new FormatError();
        return end;
    }
}
