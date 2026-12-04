namespace Ids.Core.Model;

/// <summary>One period's low and high (the only prices the classic program draws).</summary>
public sealed record HighLow(DateOnly Date, decimal Low, decimal High);
