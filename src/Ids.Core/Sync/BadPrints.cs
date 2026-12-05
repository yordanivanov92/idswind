using Ids.Core.Model;

namespace Ids.Core.Sync;

/// <summary>
/// Trims Yahoo's bad prints: a single day whose high (or low) sits far outside that day's open and close,
/// such as Barclays on 23/03/2026 (open 364.65, close 382.25, high 507.45). IDS Charting draws only the
/// high-low range, so one such day makes a long bar and a false swing high or low.
/// <para>
/// A high above max(open, close), or a low below min(open, close), is cut back to it when it is both more
/// than <see cref="MinWick"/> (5%) away and more than <see cref="RangeFactor"/> (6) times the instrument's
/// typical daily range (the median high/low range of up to <see cref="Window"/> trading days on each side).
/// The second test keeps genuine wide days in turbulent weeks: on 16/03/2020 many shares had 10-30% lows,
/// but so had the days around them.
/// </para>
/// <para>
/// On the 2003-2026 history of the FTSE 100/250 and ETFs (about 700,000 days) this cuts about 1 day in 1,000:
/// 93 in the last 12 months (Unilever, LSEG, Barclays, the iShares FTSE 100 ETF, the FTSE 250 index...),
/// 1 in March 2020, none in the autumn 2022 gilts crisis, 7 in September-October 2008 (mostly thinly
/// traded shares).
/// </para>
/// Days without an open or close, or with fewer than <see cref="MinNeighbours"/> days around, are left alone.
/// The store keeps Yahoo's prices; this cleans what is drawn (the classic tables and today's live bar).
/// </summary>
public static class BadPrints
{
    public const decimal MinWick = 0.05m;
    public const decimal RangeFactor = 6m;
    public const int Window = 10;
    public const int MinNeighbours = 5;

    /// <summary>One cut: Side is "high" or "low".</summary>
    public sealed record Trim(DateOnly Date, string Side, decimal From, decimal To);

    /// <summary>The series (sorted by date) with bad highs and lows cut back; unchanged bars are the same instances.</summary>
    public static IReadOnlyList<DailyBar> Clean(IReadOnlyList<DailyBar> bars, out IReadOnlyList<Trim> trims)
    {
        var ranges = bars.Select(Range).ToArray();
        var result = new DailyBar[bars.Count];
        var cuts = new List<Trim>();
        for (int i = 0; i < bars.Count; i++)
        {
            result[i] = bars[i];
            if (!Candidate(bars[i])) continue;
            var around = new List<decimal>(2 * Window);
            for (int j = Math.Max(0, i - Window); j <= Math.Min(bars.Count - 1, i + Window); j++)
                if (j != i) around.Add(ranges[j]);
            result[i] = Cut(bars[i], around, cuts);
        }
        trims = cuts;
        return result;
    }

    /// <summary>One bar (today's live bar) judged against the given days (the last ones before it).</summary>
    public static DailyBar CleanBar(DailyBar bar, IReadOnlyList<DailyBar> neighbours, out Trim? trim)
    {
        var cuts = new List<Trim>();
        var clean = Candidate(bar) ? Cut(bar, neighbours.Select(Range).ToList(), cuts) : bar;
        trim = cuts.FirstOrDefault();
        return clean;
    }

    private static DailyBar Cut(DailyBar b, List<decimal> around, List<Trim> cuts)
    {
        if (around.Count < MinNeighbours) return b;
        var limit = 1 + Math.Max(MinWick, RangeFactor * Median(around));
        var top = Math.Max(b.Open!.Value, b.Close!.Value);
        var bottom = Math.Min(b.Open.Value, b.Close.Value);
        var clean = b;
        if (b.High > top * limit)
        {
            cuts.Add(new Trim(b.Date, "high", b.High, top));
            clean = clean with { High = top };
        }
        if (b.Low * limit < bottom)
        {
            cuts.Add(new Trim(b.Date, "low", b.Low, bottom));
            clean = clean with { Low = bottom };
        }
        return clean;
    }

    private static bool Candidate(DailyBar b) => b is { Open: > 0, Close: > 0, Low: > 0 };

    private static decimal Range(DailyBar b) => b.Low > 0 ? b.High / b.Low - 1 : 0;

    private static decimal Median(List<decimal> values)
    {
        values.Sort();
        int n = values.Count;
        return n % 2 == 1 ? values[n / 2] : (values[n / 2 - 1] + values[n / 2]) / 2;
    }
}
