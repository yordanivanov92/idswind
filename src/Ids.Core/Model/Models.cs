namespace Ids.Core.Model;

/// <summary>One period's low and high (the only prices the classic program draws).</summary>
public sealed record HighLow(DateOnly Date, decimal Low, decimal High);

/// <summary>One trading day as the provider reports it (prices as quoted: GBp, points, USD...).</summary>
public sealed record DailyBar(DateOnly Date, decimal? Open, decimal High, decimal Low, decimal? Close, long? Volume);

/// <summary>A share split or consolidation: Numerator new shares for every Denominator old.</summary>
public sealed record SplitEvent(DateOnly Date, decimal Numerator, decimal Denominator);

public sealed record DailyHistory(string Symbol, string Currency, IReadOnlyList<DailyBar> Bars, IReadOnlyList<SplitEvent> Splits);

public sealed record IntradayBar(DateTimeOffset Time, decimal Open, decimal High, decimal Low, decimal Close);

/// <summary>Latest (about 15-minute delayed) values for the session that contains Time; PreviousClose is the
/// session before's close.</summary>
public sealed record Quote(string Symbol, decimal Last, decimal DayHigh, decimal DayLow, decimal? DayOpen, DateTimeOffset Time,
    decimal? PreviousClose = null, long? Volume = null);

/// <summary>An instrument in the store. IdsKey links it to the classic program (e.g. LO,0001); HistoryFrom is where its stored history starts.</summary>
public sealed record Instrument(string Symbol, string Name, string Kind, string Currency, string? IdsKey, DateOnly? HistoryFrom, bool Active);
