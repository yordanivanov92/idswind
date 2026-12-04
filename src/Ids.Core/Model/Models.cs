namespace Ids.Core.Model;

/// <summary>One period's low and high (the only prices the classic program draws).</summary>
public sealed record HighLow(DateOnly Date, decimal Low, decimal High);

/// <summary>One trading day as the provider reports it (prices as quoted: GBp, points, USD...).</summary>
public sealed record DailyBar(DateOnly Date, decimal? Open, decimal High, decimal Low, decimal? Close, long? Volume);
