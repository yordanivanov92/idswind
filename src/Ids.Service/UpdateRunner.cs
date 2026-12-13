using System.Globalization;
using System.Text.Json;
using Ids.Core.Mapping;
using Ids.Core.Model;
using Ids.Core.Providers;
using Ids.Core.Store;
using Ids.Core.Sync;
using Ids.Core.Time;
using Ids.Core.Universe;
using Microsoft.Extensions.Logging;

namespace Ids.Service;

/// <summary>Opens the classic tables for one run.</summary>
public interface IClassicOpener
{
    /// <summary>Classic writes run only while IdsWinV2 is closed (until the Windows 11 test confirms BDE locking).</summary>
    bool IsProgramRunning();

    /// <summary>Starting check, backup on first write, then the sink; a null sink means the folder must not be written.</summary>
    ClassicConnection Open(PriceStore store, IReadOnlyDictionary<string, MappingEntry> mapping, ILogger log);
}

public sealed class ClassicConnection(IClassicSink? sink, IReadOnlyList<string> problems, IDisposable? owner = null) : IDisposable
{
    public IClassicSink? Sink { get; } = sink;
    public IReadOnlyList<string> Problems { get; } = problems;
    public void Dispose() => owner?.Dispose();
}

/// <summary>
/// One update: the store from Yahoo, then the classic tables. While IDS Charting is open only the store is
/// updated (<see cref="RunRecord.ClassicPending"/>); if it is opened during the run, the remaining classic
/// writes are put off. Running again later writes them without fetching anything. The first run is a
/// backfill. The last session and the run's outcome are kept in the store.
/// </summary>
public sealed class UpdateRunner(
    PriceStore store,
    IPriceProvider provider,
    Func<CancellationToken, Task<IReadOnlyList<UniverseEntry>>> universe,
    IReadOnlyDictionary<string, MappingEntry> mapping,
    IClassicOpener? classic,
    TimeProvider clock,
    ILogger log)
{
    public const string LastSessionKey = "service.last_session";
    public const string LastRunKey = "service.last_run";

    public DateOnly? LastSession =>
        DateOnly.TryParseExact(store.GetMeta(LastSessionKey), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d : null;

    public RunRecord? LastRun
    {
        get
        {
            var json = store.GetMeta(LastRunKey);
            try { return json is null ? null : JsonSerializer.Deserialize<RunRecord>(json); }
            catch (JsonException) { return null; }
        }
    }

    public async Task<RunRecord> RunAsync(CancellationToken ct)
    {
        var session = LondonCalendar.LastCompletedSession(clock.GetUtcNow());
        var mode = LastSession is null ? SyncMode.Backfill : SyncMode.Daily;
        var attempt = LastSession == session && LastRun is { } previous ? previous.Attempt + 1 : 1;
        string? classicProblem = null;
        var pending = false;
        ClassicConnection? connection = null;
        GuardedSink? sink = null;
        try
        {
            if (classic is not null)
            {
                if (classic.IsProgramRunning())
                {
                    pending = true;
                    log.LogInformation("IDS Charting is open: updating the price store only; its tables follow when it is closed");
                }
                else
                {
                    try
                    {
                        connection = classic.Open(store, mapping, log);
                        if (connection.Sink is null)
                        {
                            classicProblem = "the IDS folder is not the original IDS data, so nothing was written to it ("
                                + string.Join("; ", connection.Problems.Take(3)) + ")";
                            log.LogError("The IDS folder is not the original IDS data; restore Shared and Private.V20 from idswin.zip");
                            foreach (var p in connection.Problems) log.LogError("  {Problem}", p);
                        }
                        else sink = new GuardedSink(connection.Sink, classic.IsProgramRunning);
                    }
                    catch (Exception e) when (e is not OperationCanceledException)
                    {
                        classicProblem = "cannot open the IDS tables: " + e.Message;
                        log.LogError(e, "Cannot open the IDS tables");
                    }
                }
            }

            var count = 0;
            async Task<IReadOnlyList<UniverseEntry>> Counted(CancellationToken t)
            {
                var all = await universe(t);
                count = all.Count;
                return all;
            }

            SyncReport report;
            try
            {
                report = await new SyncEngine(provider, store, Counted, mapping, sink, clock, log).RunAsync(mode, ct);
            }
            catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                log.LogError(e, "Update failed");
                return Save(new RunRecord(clock.GetUtcNow(), 0, 0, 0, 0, 0, pending, e.Message, attempt));
            }

            if (sink is not null)
            {
                // the folders follow the instruments; a failure here costs this run's folder changes only
                try { ((IClassicSink)sink).Finish(); }
                catch (Exception e) when (e is not OperationCanceledException) { log.LogError(e, "Folders could not be brought up to date"); }
            }

            string? problem = classicProblem;
            if (count > 0 && report.Failed == count)
                problem = "no instrument could be updated (" + report.Errors.FirstOrDefault() + ")";
            else
                store.SetMeta(LastSessionKey, session.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));

            return Save(new RunRecord(clock.GetUtcNow(), report.Updated + report.Resynced, report.Added, report.Failed,
                report.Held, report.Deferred, pending || report.Deferred > 0, problem, attempt));
        }
        finally
        {
            connection?.Dispose();
        }
    }

    private RunRecord Save(RunRecord r)
    {
        store.SetMeta(LastRunKey, JsonSerializer.Serialize(r));
        return r;
    }

    /// <summary>Puts off each classic write while the classic program is open.</summary>
    private sealed class GuardedSink(IClassicSink inner, Func<bool> programRunning) : IClassicSink
    {
        public void Apply(Instrument instrument, IReadOnlyList<DailyBar> fullHistory)
        {
            if (programRunning()) throw new ClassicDeferredException("IDS Charting is open");
            inner.Apply(instrument, fullHistory);
        }

        public void Finish()
        {
            if (!programRunning()) inner.Finish();   // otherwise the next run does it
        }
    }
}
