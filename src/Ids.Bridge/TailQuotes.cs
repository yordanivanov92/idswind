using Ids.Core.Model;
using Ids.Core.Store;
using Ids.Core.Sync;
using Ids.Core.Time;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Ids.Bridge;

/// <summary>
/// Decides what to send for one Price Tails request. The program draws a tail bar after the chart's last
/// stored day whenever its own date is past it, so a quote is sent only while its session is London's
/// today: at weekends, on holidays and before the open the reply is empty, and no phantom day appears.
/// The previous close (the program shows Last − Close as the change) comes from the quote, else from the store.
/// A bad print in today's high or low is cut back, as in the daily bars.
/// </summary>
public sealed class TailQuotes(Func<SymbolResolver> loadResolver, LiveQuoteCache cache, PriceStore store, TimeProvider clock,
    ILogger? log = null)
{
    public static readonly TimeSpan ResolverTtl = TimeSpan.FromMinutes(10);

    private readonly ILogger _log = log ?? NullLogger.Instance;
    private readonly Lock _lock = new();
    private readonly HashSet<string> _unknownLogged = new(StringComparer.OrdinalIgnoreCase);
    private SymbolResolver? _resolver;
    private DateTimeOffset _resolverLoaded;
    private bool _resolverFailing;

    public async Task<Quote?> ForRequestAsync(string requested, CancellationToken ct)
    {
        var symbol = Resolver()?.Resolve(requested);
        if (symbol is null)
        {
            bool first;
            lock (_lock) first = _unknownLogged.Add(requested);
            if (first) _log.LogInformation("Price Tails: no followed instrument for \"{Requested}\"; its charts get no live bar", requested);
            return null;
        }

        var q = await cache.GetAsync(symbol, ct);
        if (q is null) return null;
        var session = LondonCalendar.ToLondonDate(q.Time);
        if (session != LondonCalendar.ToLondonDate(clock.GetUtcNow())) return null;
        var before = store.GetDailyBars(symbol, session.AddDays(-21), session.AddDays(-1));
        q = WithoutBadPrint(q, session, before);
        return q.PreviousClose is null ? q with { PreviousClose = before.LastOrDefault(b => b.Close is not null)?.Close } : q;
    }

    /// <summary>Today's high/low cut back like the daily bars (<see cref="BadPrints"/>), judged on the days before it.</summary>
    private static Quote WithoutBadPrint(Quote q, DateOnly session, IReadOnlyList<DailyBar> before)
    {
        var today = new DailyBar(session, q.DayOpen, q.DayHigh, q.DayLow, q.Last, null);
        var clean = BadPrints.CleanBar(today, before.TakeLast(BadPrints.Window).ToList(), out var trim);
        return trim is null ? q : q with { DayHigh = clean.High, DayLow = clean.Low };
    }

    private SymbolResolver? Resolver()
    {
        lock (_lock)
        {
            var now = clock.GetUtcNow();
            if (_resolver is not null && now - _resolverLoaded < ResolverTtl) return _resolver;
            try
            {
                _resolver = loadResolver();
                _resolverLoaded = now;
                _unknownLogged.Clear();
                _resolverFailing = false;
            }
            catch (Exception e)
            {
                // Keep the old list if there is one; try again on the next request.
                if (!_resolverFailing) _log.LogWarning("Price Tails: cannot read the symbol lists ({Reason})", e.Message);
                _resolverFailing = true;
            }
            return _resolver;
        }
    }
}
