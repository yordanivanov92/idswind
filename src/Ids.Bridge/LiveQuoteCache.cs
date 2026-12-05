using Ids.Core.Model;
using Ids.Core.Providers;
using Ids.Core.Store;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Ids.Bridge;

/// <summary>
/// Latest quotes per symbol, fetched at most once per <c>ttl</c> (the program asks every 5 seconds for each
/// open chart). Requests that arrive while a fetch is running share it. A failed fetch gives null and is
/// tried again after <see cref="FailureTtl"/>. Outside market hours the provider's quote is the last
/// session's; deciding whether to show it is the caller's job. Each fetch also saves the symbol's
/// 15-minute bars to the store, in the background.
/// </summary>
public sealed class LiveQuoteCache(IPriceProvider provider, PriceStore store, TimeProvider clock, TimeSpan ttl, ILogger? log = null)
    : IDisposable
{
    public static readonly TimeSpan FailureTtl = TimeSpan.FromMinutes(1);
    public static readonly TimeSpan FetchTimeout = TimeSpan.FromSeconds(30);

    private sealed record Entry(DateTimeOffset Started, Task<Quote?> Quote);

    private readonly ILogger _log = log ?? NullLogger.Instance;
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _failing = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<Task, bool> _background = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly Lock _lock = new();

    public Task<Quote?> GetAsync(string symbol, CancellationToken ct)
    {
        TaskCompletionSource<Quote?> fetch;
        lock (_lock)
        {
            var now = clock.GetUtcNow();
            if (_entries.TryGetValue(symbol, out var e) && !Expired(e, now)) return e.Quote.WaitAsync(ct);
            fetch = new TaskCompletionSource<Quote?>(TaskCreationOptions.RunContinuationsAsynchronously);
            _entries[symbol] = new Entry(now, fetch.Task);
        }
        _ = FetchAsync(symbol, fetch);
        return fetch.Task.WaitAsync(ct);
    }

    private bool Expired(Entry e, DateTimeOffset now) =>
        e.Quote.IsCompleted && now - e.Started >= (e.Quote.Result is null ? FailureTtl : ttl);

    private async Task FetchAsync(string symbol, TaskCompletionSource<Quote?> result)
    {
        Quote? quote = null;
        try
        {
            using var timeout = new CancellationTokenSource(FetchTimeout, clock);
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token, _stop.Token);
            quote = await provider.GetQuoteAsync(symbol, cts.Token);
            bool recovered;
            lock (_lock) recovered = _failing.Remove(symbol);
            if (recovered) _log.LogInformation("{Symbol}: live prices are back", symbol);
            Track(SaveIntradayAsync(symbol));
        }
        catch (Exception e)
        {
            bool first;
            lock (_lock) first = _failing.Add(symbol);
            if (first) _log.LogWarning("{Symbol}: no live price ({Reason}); trying again every minute", symbol, Reason(e));
        }
        finally
        {
            result.SetResult(quote);
        }
    }

    private async Task SaveIntradayAsync(string symbol)
    {
        try
        {
            using var timeout = new CancellationTokenSource(FetchTimeout, clock);
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token, _stop.Token);
            var bars = await provider.GetIntraday15mAsync(symbol, cts.Token);
            if (bars.Count > 0) store.ReplaceIntraday(symbol, bars);
        }
        catch (Exception e)
        {
            _log.LogDebug("{Symbol}: 15-minute bars not saved ({Reason})", symbol, Reason(e));
        }
    }

    private static string Reason(Exception e) => e switch
    {
        ProviderException p => p.Reason,
        OperationCanceledException => "timed out",
        _ => e.Message,
    };

    private void Track(Task t)
    {
        lock (_lock) _background[t] = true;
        t.ContinueWith(done => { lock (_lock) _background.Remove(done); }, TaskScheduler.Default);
    }

    /// <summary>Waits for background saves (tests).</summary>
    internal Task IdleAsync()
    {
        lock (_lock) return Task.WhenAll(_background.Keys.ToArray());
    }

    /// <summary>Cancels running fetches. The token source is not disposed, so a fetch still starting cannot hit a disposed token.</summary>
    public void Dispose() => _stop.Cancel();
}
