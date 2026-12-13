using System.Globalization;
using Ids.Core.Mapping;
using Ids.Core.Model;
using Ids.Core.Providers;
using Ids.Core.Store;
using Ids.Core.Time;
using Ids.Core.Universe;
using Microsoft.Extensions.Logging;

namespace Ids.Core.Sync;

public enum SyncMode { Backfill, Daily }

/// <summary>Deferred: classic writes put off because the classic program was opened (written on a later run).</summary>
public sealed record SyncReport(int Updated, int Added, int Failed, int Held, int Resynced, IReadOnlyList<string> Errors, int Deferred = 0);

/// <summary>Where the store's history goes next (the classic tables). Called with the instrument's FULL store history.</summary>
public interface IClassicSink
{
    void Apply(Instrument instrument, IReadOnlyList<DailyBar> fullHistory);

    /// <summary>After every instrument of the run is written (the classic folders follow the instruments).</summary>
    void Finish() { }
}

/// <summary>Yahoo did not answer for several instruments in a row: the run stops rather than try every other
/// instrument the same way (and is tried again later).</summary>
public sealed class ProviderUnavailableException(string message, Exception inner) : Exception(message, inner);

/// <summary>Thrown by a sink that must not write now (the classic program is open). Not a failure: the instrument's
/// classic write stays due and happens on a later run.</summary>
public sealed class ClassicDeferredException(string reason) : Exception(reason);

/// <summary>
/// Brings every universe instrument's store history up to the last completed London session, then hands
/// changed instruments to the classic sink. Per instrument (a failure never stops the others):
/// <list type="bullet">
/// <item>fetch from 30 days before the first missing (or held) day, so recent stored days can be compared;</item>
/// <item>zero/negative bars are rejected;</item>
/// <item>recent stored days that Yahoo now reports slightly differently (the closing auction, a correction)
///   take Yahoo's new values;</item>
/// <item>a new split event, or a stored day that Yahoo now reports more than 2% differently, means Yahoo
///   re-based its history: the whole history is re-fetched and replaced ("resync");</item>
/// <item>otherwise a move of more than 50% against the last accepted day is held back unless Yahoo's next
///   day confirms the new level (so a genuine crash is accepted a day later and nothing freezes);</item>
/// <item>the classic sink is called when the store holds days it has not written yet (or after a resync,
///   or always in Backfill mode), with bad highs and lows trimmed (<see cref="BadPrints"/>); a failed
///   classic write is retried on the next run;</item>
/// <item>a symbol Yahoo answers "not found" for in <see cref="RetireAfterSessions"/> different sessions is no
///   longer updated (taken over, delisted, or a mistyped ETF); after <see cref="MaxUnanswered"/> instruments
///   in a row without any answer the run stops (<see cref="ProviderUnavailableException"/>).</item>
/// </list>
/// </summary>
public sealed class SyncEngine(
    IPriceProvider provider,
    PriceStore store,
    Func<CancellationToken, Task<IReadOnlyList<UniverseEntry>>> universe,
    IReadOnlyDictionary<string, MappingEntry> mapping,
    IClassicSink? classic,
    TimeProvider clock,
    ILogger log)
{
    /// <summary>Linked instruments keep the overlap month in the store so the classic join can be re-derived.</summary>
    public static readonly DateOnly LinkedHistoryFrom = new(2003, 9, 1);
    public const int NewHistoryMonths = 12;
    public const int RecheckDays = 30;
    public const decimal MaxDailyMove = 0.5m;
    public const decimal HistoryTolerance = 0.02m;
    public const int MaxUnanswered = 5;
    public const int RetireAfterSessions = 5;

    public static string ClassicDoneKey(string symbol) => "classic.done." + symbol;
    public static string NotFoundKey(string symbol) => "sync.notfound." + symbol;

    private enum Outcome { None, Added, Updated, Resynced }

    public async Task<SyncReport> RunAsync(SyncMode mode, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var to = LondonCalendar.LastCompletedSession(now);
        var today = LondonCalendar.ToLondonDate(now);
        var entries = await universe(ct);
        var known = store.GetInstruments().ToDictionary(i => i.Symbol, StringComparer.OrdinalIgnoreCase);
        int updated = 0, added = 0, failed = 0, held = 0, resynced = 0, deferred = 0, unanswered = 0;
        var errors = new List<string>();
        log.LogInformation("{Mode} sync of {Count} instruments up to {To}", mode, entries.Count, to);

        foreach (var entry in entries)
        {
            ct.ThrowIfCancellationRequested();
            var stage = "prices";
            Instrument? instrument = null;
            try
            {
                instrument = Ensure(entry, known, today);
                if (!instrument.Active) continue;
                var outcome = await SyncPricesAsync(instrument, to, ct);
                unanswered = 0;
                store.DeleteMeta(NotFoundKey(instrument.Symbol));
                switch (outcome)
                {
                    case Outcome.Added: added++; break;
                    case Outcome.Updated: updated++; break;
                    case Outcome.Resynced: resynced++; break;
                }
                held += store.GetHeldDays(instrument.Symbol).Count;
                if (classic is not null)
                {
                    stage = "classic";
                    ApplyClassic(instrument.Symbol, mode);
                }
            }
            catch (ClassicDeferredException)
            {
                deferred++;
            }
            catch (ProviderException e) when (e.NotFound && instrument is not null)
            {
                unanswered = 0;
                if (NotFoundAgain(instrument, to))
                {
                    log.LogWarning("{Symbol}: Yahoo has had no prices for it in {Sessions} sessions; no longer updated " +
                        "(taken over, delisted or mistyped; its chart keeps the prices it has)", instrument.Symbol, RetireAfterSessions);
                    continue;
                }
                failed++;
                errors.Add($"{entry.Symbol} ({stage}): {e.Message}");
                log.LogError("{Symbol}: Yahoo does not know this symbol ({Reason})", entry.Symbol, e.Reason);
            }
            catch (Exception e) when (!(e is OperationCanceledException && ct.IsCancellationRequested))
            {
                failed++;
                errors.Add($"{entry.Symbol} ({stage}): {e.Message}");
                if (stage == "prices" && e is ProviderException or HttpRequestException)
                {
                    log.LogError("{Symbol}: no prices ({Reason})", entry.Symbol, e.Message);
                    if (++unanswered >= MaxUnanswered)
                        throw new ProviderUnavailableException(
                            $"Yahoo Finance did not answer for {MaxUnanswered} instruments in a row ({e.Message})", e);
                }
                else log.LogError(e, "{Symbol}: {Stage} update failed", entry.Symbol, stage);
            }
        }

        var report = new SyncReport(updated, added, failed, held, resynced, errors, deferred);
        log.LogInformation("Sync done: {Updated} updated, {Added} added, {Resynced} resynced, {Held} held days, {Failed} failed",
            updated, added, resynced, held, failed);
        if (deferred > 0) log.LogInformation("{Deferred} classic updates wait until IDS Charting is closed", deferred);
        return report;
    }

    private Instrument Ensure(UniverseEntry e, Dictionary<string, Instrument> known, DateOnly today)
    {
        if (known.TryGetValue(e.Symbol, out var existing)) return existing;
        var link = mapping.TryGetValue(e.Symbol, out var m) && m.IsLink ? m : null;
        var i = new Instrument(e.Symbol, e.Name, e.Kind, "", link?.IdsKey,
            link is null ? today.AddMonths(-NewHistoryMonths) : LinkedHistoryFrom, true);
        store.UpsertInstrument(i);
        known[e.Symbol] = i;
        log.LogInformation("{Symbol}: new instrument ({How}), history from {From}", e.Symbol,
            link is null ? "new" : $"linked to {link.IdsKey}", i.HistoryFrom);
        return i;
    }

    private async Task<Outcome> SyncPricesAsync(Instrument instrument, DateOnly to, CancellationToken ct)
    {
        var symbol = instrument.Symbol;
        var last = store.GetLastDailyDate(symbol);
        var heldDays = store.GetHeldDays(symbol).Select(h => h.Date).ToHashSet();
        if (last is { } l && l >= to && heldDays.Count == 0) return Outcome.None;

        DateOnly historyFrom = instrument.HistoryFrom ?? to.AddMonths(-NewHistoryMonths);
        DateOnly from = last is null
            ? historyFrom
            : Min(last.Value.AddDays(1), heldDays.Count > 0 ? heldDays.Min() : DateOnly.MaxValue).AddDays(-RecheckDays);
        if (from > to) return Outcome.None;

        var history = await provider.GetDailyAsync(symbol, from, to, ct);
        UpdateCurrency(instrument, history.Currency);
        var bars = Valid(symbol, history.Bars);

        if (last is not null && YahooRebased(symbol, history, bars, from, last.Value) is { } why)
        {
            log.LogWarning("{Symbol}: {Why}; re-fetching the whole history from {From}", symbol, why, historyFrom);
            var full = await provider.GetDailyAsync(symbol, historyFrom, to, ct);
            var fullBars = Valid(symbol, full.Bars);
            var storedFirst = store.GetFirstDailyDate(symbol);
            if (fullBars.Count == 0 || storedFirst is { } first && fullBars[0].Date > first.AddDays(7))
                throw new InvalidOperationException(
                    $"Yahoo's re-based history starts {(fullBars.Count == 0 ? "nowhere" : fullBars[0].Date)}, after the stored {storedFirst}; nothing replaced");
            // screened like a first download: a glitch inside the re-based history is held back too
            var (good, glitches) = Screen(symbol, fullBars, null, [], historyFrom);
            store.ReplaceDailyBars(symbol, good);
            store.UpsertSplits(symbol, full.Splits);
            store.ClearHeldDays(symbol);
            foreach (var g in glitches)
            {
                log.LogWarning("{Symbol}: {Date} held back (more than 50% move, not confirmed, history unchanged)", symbol, g.Date);
                store.AddHeldDay(symbol, g.Date, "more than 50% move without a split; waiting for confirmation");
            }
            store.SetMeta(ClassicDoneKey(symbol), "resync");
            return Outcome.Resynced;
        }

        var revised = last is null ? [] : Revised(symbol, bars, from, last.Value, heldDays);
        if (revised.Count > 0)
        {
            store.UpsertDailyBars(symbol, revised);
            MarkClassicDueFrom(symbol, revised[0].Date);
        }

        var (accepted, suspicious) = Screen(symbol, bars, last, heldDays, from);
        store.UpsertDailyBars(symbol, accepted);
        store.UpsertSplits(symbol, history.Splits);
        foreach (var d in heldDays.Where(d => !suspicious.Any(s => s.Date == d))) store.RemoveHeldDay(symbol, d);
        foreach (var s in suspicious)
        {
            if (!heldDays.Contains(s.Date))
                log.LogWarning("{Symbol}: {Date} held back (more than 50% move, not confirmed, history unchanged)", symbol, s.Date);
            store.AddHeldDay(symbol, s.Date, "more than 50% move without a split; waiting for confirmation");
        }
        return accepted.Count == 0 && revised.Count == 0 ? Outcome.None : last is null ? Outcome.Added : Outcome.Updated;
    }

    /// <summary>Re-fetched stored days whose prices Yahoo now reports differently (within the resync tolerance,
    /// which YahooRebased has checked): the closing auction after an early run, or a correction.</summary>
    private List<DailyBar> Revised(string symbol, List<DailyBar> bars, DateOnly from, DateOnly last, HashSet<DateOnly> heldDays)
    {
        var stored = store.GetDailyBars(symbol, from, last).ToDictionary(b => b.Date);
        return bars.Where(b => b.Date <= last && !heldDays.Contains(b.Date) && stored.TryGetValue(b.Date, out var s)
            && (s.Open, s.High, s.Low, s.Close) != (b.Open, b.High, b.Low, b.Close)).ToList();
    }

    /// <summary>The classic tables are rewritten on the next ApplyClassic, logging trims from that day on.</summary>
    private void MarkClassicDueFrom(string symbol, DateOnly firstChanged)
    {
        var done = store.GetMeta(ClassicDoneKey(symbol));
        if (DateOnly.TryParseExact(done, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) && d >= firstChanged)
            store.SetMeta(ClassicDoneKey(symbol), firstChanged.AddDays(-1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
    }

    /// <summary>Counts a "not found" answer once per session; true when the instrument has just been retired.</summary>
    private bool NotFoundAgain(Instrument instrument, DateOnly session)
    {
        var key = NotFoundKey(instrument.Symbol);
        var parts = store.GetMeta(key)?.Split('|');
        int count = parts is [var c, _] && int.TryParse(c, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : 0;
        var sessionText = session.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (parts is [_, var lastSession] && lastSession == sessionText) return false;
        count++;
        if (count < RetireAfterSessions)
        {
            store.SetMeta(key, string.Create(CultureInfo.InvariantCulture, $"{count}|{sessionText}"));
            return false;
        }
        var current = store.GetInstruments().First(i => i.Symbol == instrument.Symbol);
        store.UpsertInstrument(current with { Active = false });
        store.DeleteMeta(key);
        return true;
    }

    /// <summary>Why Yahoo's history no longer matches the store (a split we have not seen, or re-based prices), or null.</summary>
    private string? YahooRebased(string symbol, DailyHistory history, List<DailyBar> bars, DateOnly from, DateOnly last)
    {
        var knownSplits = store.GetSplits(symbol).Select(s => s.Date).ToHashSet();
        if (history.Splits.FirstOrDefault(s => !knownSplits.Contains(s.Date)) is { } split)
            return $"new split {split.Numerator}:{split.Denominator} on {split.Date}";
        var stored = store.GetDailyBars(symbol, from, last).ToDictionary(b => b.Date);
        foreach (var b in bars)
            if (stored.TryGetValue(b.Date, out var s) && Math.Abs(Mid(b) / Mid(s) - 1) > HistoryTolerance)
                return $"Yahoo now reports {b.Date} at {Mid(b):0.####} instead of {Mid(s):0.####}";
        return null;
    }

    /// <summary>Splits the fetched bars that are new (or held) into accepted and held-back ones.</summary>
    private (List<DailyBar> Accepted, List<DailyBar> Suspicious) Screen(
        string symbol, List<DailyBar> bars, DateOnly? last, HashSet<DateOnly> heldDays, DateOnly from)
    {
        var timeline = new SortedList<DateOnly, DailyBar>();
        if (last is not null)
            foreach (var b in store.GetDailyBars(symbol, from.AddDays(-14), last)) timeline[b.Date] = b;
        var accepted = new List<DailyBar>();
        var suspicious = new List<DailyBar>();
        for (int i = 0; i < bars.Count; i++)
        {
            var c = bars[i];
            if (last is not null && c.Date <= last && !heldDays.Contains(c.Date)) continue;
            if (Before(timeline, c.Date) is { } prev && BigMove(prev, c))
            {
                var next = i + 1 < bars.Count ? bars[i + 1] : null;
                if (next is null || !Confirms(next, c, prev)) { suspicious.Add(c); continue; }
            }
            accepted.Add(c);
            timeline[c.Date] = c;
        }
        return (accepted, suspicious);
    }

    private void ApplyClassic(string symbol, SyncMode mode)
    {
        var last = store.GetLastDailyDate(symbol);
        if (last is null) return;
        var done = store.GetMeta(ClassicDoneKey(symbol));
        var written = DateOnly.TryParseExact(done, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var doneDate)
            ? doneDate : (DateOnly?)null;
        bool due = mode == SyncMode.Backfill || written is null || written < last.Value;
        if (!due) return;
        var instrument = store.GetInstruments().First(i => i.Symbol.Equals(symbol, StringComparison.OrdinalIgnoreCase));
        var history = BadPrints.Clean(store.GetDailyBars(symbol), out var trims);
        classic!.Apply(instrument, history);
        store.SetMeta(ClassicDoneKey(symbol), last.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        LogTrims(symbol, trims.Where(t => written is null || t.Date > written).ToList());
    }

    /// <summary>The cuts among the days written for the first time (every run re-cleans the whole history).</summary>
    private void LogTrims(string symbol, List<BadPrints.Trim> trims)
    {
        if (trims.Count == 0) return;
        const int shown = 5;
        var list = string.Join(", ", trims.Take(shown).Select(t => string.Create(CultureInfo.InvariantCulture,
            $"{t.Date:yyyy-MM-dd} {t.Side} {t.From:0.####} to {t.To:0.####}")));
        log.LogInformation("{Symbol}: bad prices trimmed in the charts: {List}{More}", symbol, list,
            trims.Count > shown ? $" and {trims.Count - shown} more" : "");
    }

    private void UpdateCurrency(Instrument instrument, string currency)
    {
        if (currency.Length == 0) return;
        var current = store.GetInstruments().First(i => i.Symbol == instrument.Symbol);
        if (current.Currency != currency) store.UpsertInstrument(current with { Currency = currency });
    }

    private List<DailyBar> Valid(string symbol, IReadOnlyList<DailyBar> bars)
    {
        var ok = bars.Where(b => b.High > 0 && b.Low > 0 && b.Low <= b.High && b.Open is null or > 0 && b.Close is null or > 0)
            .OrderBy(b => b.Date).ToList();
        if (ok.Count < bars.Count)
            log.LogWarning("{Symbol}: rejected {Count} bars with zero, negative or inverted prices ({Dates})", symbol,
                bars.Count - ok.Count, string.Join(", ", bars.Except(ok).Select(b => b.Date)));
        return ok;
    }

    private static DailyBar? Before(SortedList<DateOnly, DailyBar> timeline, DateOnly date)
    {
        var keys = timeline.Keys;
        int lo = 0, hi = keys.Count - 1, found = -1;
        while (lo <= hi)
        {
            int mid = (lo + hi) / 2;
            if (keys[mid] < date) { found = mid; lo = mid + 1; } else hi = mid - 1;
        }
        return found < 0 ? null : timeline.Values[found];
    }

    private static bool BigMove(DailyBar from, DailyBar to)
    {
        var r = Mid(to) / Mid(from);
        return r > 1 + MaxDailyMove || r < 1 - MaxDailyMove;
    }

    /// <summary>The day after a big move confirms it when it stays nearer the new level than the old one
    /// (a stray high that reverts by less than 50% does not).</summary>
    private static bool Confirms(DailyBar next, DailyBar moved, DailyBar before) =>
        Math.Abs(Math.Log((double)(Mid(next) / Mid(moved)))) < Math.Abs(Math.Log((double)(Mid(next) / Mid(before))));

    private static decimal Mid(DailyBar b) => (b.High + b.Low) / 2;

    private static DateOnly Min(DateOnly a, DateOnly b) => a < b ? a : b;
}
