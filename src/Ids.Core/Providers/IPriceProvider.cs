using Ids.Core.Model;

namespace Ids.Core.Providers;

/// <summary>A source of prices. Yahoo today; swappable because Yahoo's endpoint is unofficial.</summary>
public interface IPriceProvider
{
    /// <summary>Daily bars dated (London) from..to inclusive, plus split events.</summary>
    Task<DailyHistory> GetDailyAsync(string symbol, DateOnly from, DateOnly to, CancellationToken ct);

    /// <summary>15-minute bars for the last 5 sessions.</summary>
    Task<IReadOnlyList<IntradayBar>> GetIntraday15mAsync(string symbol, CancellationToken ct);

    Task<Quote> GetQuoteAsync(string symbol, CancellationToken ct);
}

/// <summary>The provider could not give the prices. NotFound: it answered that it has no such symbol (HTTP 404),
/// as opposed to not answering at all.</summary>
public sealed class ProviderException(string symbol, string reason, bool notFound = false) : Exception($"{symbol}: {reason}")
{
    public string Symbol { get; } = symbol;
    public string Reason { get; } = reason;
    public bool NotFound { get; } = notFound;
}
