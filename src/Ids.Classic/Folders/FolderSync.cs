using System.Text.Json;
using Ids.Classic.Analyses;
using Ids.Classic.Db;
using Ids.Core.Model;
using Ids.Core.Store;
using Ids.Core.Universe;
using Microsoft.Extensions.Logging;

namespace Ids.Classic.Folders;

public sealed record FolderSyncReport(int Added, int Removed);

/// <summary>What the service made, in store meta <c>classic.folders</c>: each folder's key (−1: the client deleted
/// it), each entry it wrote, and the shares whose entry the client removed or moved (not added again while they
/// stay in that index).</summary>
public sealed class FolderRecord
{
    public Dictionary<string, short> Folders { get; set; } = new();
    public List<TrackedEntry> Entries { get; set; } = new();
    public List<DeclinedEntry> Declined { get; set; } = new();
    public List<PendingEntry> Pending { get; set; } = new();
    /// <summary>Each folder's name when the service last saw it as its own (to tell a rename from a stranger).</summary>
    public Dictionary<short, string> Names { get; set; } = new();
}

/// <summary>Written just before an entry is inserted: a run stopped between the insert and its record finds it.</summary>
public sealed record PendingEntry(short Folder, string IdsKey);

public sealed record TrackedEntry(int Window, short Folder, string IdsKey, string Hash);
public sealed record DeclinedEntry(string Folder, string IdsKey);

/// <summary>
/// Keeps the folders "FTSE 100 now", "FTSE 250 now" and "ETFs" in step with the constituent list and the ETF list
/// (folder entries design; spike S4). An entry is the service's only while its row still has the window, folder
/// and stream the service wrote: an entry the client saved an analysis into, moved or deleted is theirs and is
/// never touched, nor added again. A folder the client deleted is not made again. Entries are written once and
/// never refreshed: IDS opens them up to the last day (S4).
/// </summary>
public static class FolderSync
{
    public const string RecordKey = "classic.folders";
    public const string Description = "Daily chart (IDS Price Service)";
    /// <summary>Added to a name a client folder already has; Folder Name holds 30 characters.</summary>
    public const string Suffix = " (Price Service)";
    public const short Declined = -1;

    private static readonly (string Name, Func<Instrument, IReadOnlyDictionary<string, string>, bool> Has)[] Targets =
    [
        ("FTSE 100 now", (i, m) => i.Kind == "Stock" && m.GetValueOrDefault(i.Symbol) == Membership.Ftse100),
        ("FTSE 250 now", (i, m) => i.Kind == "Stock" && m.GetValueOrDefault(i.Symbol) == Membership.Ftse250),
        ("ETFs", (i, _) => i.Kind == "ETF"),
    ];

    public static FolderSyncReport Run(IClassicDatabase db, PriceStore store, DateOnly today, ILogger log)
    {
        var loaded = store.GetMeta(RecordKey);
        var rec = Load(loaded);
        var folders = db.Folders();
        // the folders table handed out fewer keys than the service recorded: it was restored from an older copy
        // ("Start again from the original IDS data"), so the record describes tables that are gone
        var recordedKeys = rec.Folders.Values.Where(k => k > 0).ToList();
        if (recordedKeys.Count > 0 && db.FolderCounter() < recordedKeys.Max())
        {
            log.LogInformation("IDS Charting's folders were restored from an older copy; FTSE 100 now, FTSE 250 now and ETFs are made again");
            rec = new FolderRecord();
        }
        var rows = db.AllAnalyses();
        var membership = Membership.FromStore(store);
        int added = 0, removed = 0;
        void Save() => store.SetMeta(RecordKey, JsonSerializer.Serialize(rec));
        string? NameOf(short key) => rec.Folders.FirstOrDefault(f => f.Value == key).Key;

        // the service's entries are those still as it wrote them; any other is the client's now
        var ours = new List<TrackedEntry>();
        foreach (var e in rec.Entries)
        {
            var row = rows.FirstOrDefault(r => r.WindowNo == e.Window);
            if (row is not null && row.FolderKey == e.Folder && AnalysisRecord.Hash(row.Stream) == e.Hash) ours.Add(e);
            else if (NameOf(e.Folder) is { } name) rec.Declined.Add(new DeclinedEntry(name, e.IdsKey));
        }
        rec.Entries = ours;

        var instruments = store.GetInstruments().Where(i => i.Active && i.IdsKey is not null).ToList();
        foreach (var (name, has) in Targets)
        {
            var members = instruments.Where(i => has(i, membership))
                .Select(i => (Instrument: i, History: db.GetHistory(i.IdsKey!)))
                .Where(m => m.History is not null)
                .ToList();
            var memberKeys = members.Select(m => m.Instrument.IdsKey!).ToHashSet(StringComparer.OrdinalIgnoreCase);
            rec.Declined.RemoveAll(d => d.Folder == name && !memberKeys.Contains(d.IdsKey));

            if (Resolve(name, members.Count > 0) is not ({ } key, var foundByName)) continue;

            // rows not in the record that are the service's all the same: every row of a folder found again by name
            // (it holds only service-shaped entries), and an entry a stopped run inserted (its pending mark).
            // Never any other row: an entry the client moved here from another folder stays theirs.
            foreach (var row in rows.Where(r => r.FolderKey == key && IsServiceEntry(r) && !rec.Entries.Any(e => e.Window == r.WindowNo)))
                if (foundByName || rec.Pending.Contains(new PendingEntry(key, row.IdsKey)))
                    rec.Entries.Add(new TrackedEntry(row.WindowNo, key, row.IdsKey, AnalysisRecord.Hash(row.Stream)));
            rec.Pending.RemoveAll(p => p.Folder == key);

            var present = rows.Where(r => r.FolderKey == key).Select(r => r.IdsKey).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var (instrument, history) in members.OrderBy(m => m.History!.Title, StringComparer.OrdinalIgnoreCase))
            {
                var idsKey = instrument.IdsKey!;
                if (present.Contains(idsKey) || rec.Declined.Contains(new DeclinedEntry(name, idsKey))) continue;
                if (Stream(store, instrument, idsKey, today) is not { } stream) continue;   // no prices yet
                var row = new ClassicAnalysisRow(0, key, idsKey, DateTime.Now, stream, Description, history!.Title);
                var pending = new PendingEntry(key, idsKey);
                rec.Pending.Add(pending);
                Save();   // before the write: a run stopped after it finds the entry by this mark, not twice
                var window = db.InsertAnalysis(row);
                rec.Entries.Add(new TrackedEntry(window, key, idsKey, AnalysisRecord.Hash(stream)));
                rec.Pending.Remove(pending);
                Save();
                present.Add(idsKey);
                added++;
            }

            foreach (var e in rec.Entries.Where(e => e.Folder == key && !memberKeys.Contains(e.IdsKey)).ToList())
            {
                var row = rows.First(r => r.WindowNo == e.Window);
                if (db.DeleteAnalysis(row)) removed++;
                else log.LogInformation("Folder {Folder}: {Key} was saved in IDS Charting meanwhile; left as it is", name, e.IdsKey);
                rec.Entries.Remove(e);
                Save();
            }
        }

        if (JsonSerializer.Serialize(rec) != loaded) Save();
        if (added + removed > 0) log.LogInformation("Folders: {Added} entries added, {Removed} removed", added, removed);
        return new FolderSyncReport(added, removed);

        (short Key, bool FoundByName)? Resolve(string name, bool hasMembers)
        {
            if (rec.Folders.TryGetValue(name, out var recorded))
            {
                if (recorded == Declined) return null;
                if (folders.TryGetValue(recorded, out var now))
                {
                    // a new name is the client's rename only while the service's entries are still in it; otherwise
                    // the key now belongs to a folder that is not the service's
                    if (now == rec.Names.GetValueOrDefault(recorded, now) || rec.Entries.Any(e => e.Folder == recorded))
                    {
                        rec.Names[recorded] = now;
                        return (recorded, false);
                    }
                    log.LogInformation("Folder {Folder} is now \"{Now}\" with none of the service's entries; it is left alone", name, now);
                }
                else log.LogInformation("Folder {Folder} was deleted in IDS Charting; it is not made again", name);
                rec.Folders[name] = Declined;                          // not made again, not written to
                rec.Entries.RemoveAll(e => e.Folder == recorded);
                return null;
            }
            if (!hasMembers) return null;
            foreach (var candidate in new[] { name, name + Suffix })
            {
                var same = folders.Where(f => f.Value == candidate).Select(f => f.Key).ToList();
                // one the service made before its record was lost: only if nothing of the client's is in it
                var adopt = same.Where(k => rows.Where(r => r.FolderKey == k).All(IsServiceEntry)).Cast<short?>().FirstOrDefault();
                if (adopt is { } a) { rec.Folders[name] = a; rec.Names[a] = candidate; return (a, true); }
                if (same.Count > 0) continue;   // the client's own folder of that name
                var made = db.InsertFolder(candidate);
                rec.Folders[name] = made;
                rec.Names[made] = candidate;
                Save();
                log.LogInformation("Folder {Folder} added to IDS Charting's Analysed tree", candidate);
                return (made, false);
            }
            return null;
        }
    }

    /// <summary>A price-per-grid-line near a 52-week range ÷ 8, as 1, 2, 2.5 or 5 × a power of ten.</summary>
    public static double NiceScale(double range)
    {
        var x = range / 8;
        if (!(x > 0) || !double.IsFinite(x)) return 1;
        var p = Math.Pow(10, Math.Floor(Math.Log10(x)));
        return Math.Round(new[] { 1, 2, 2.5, 5, 10 }.Select(m => m * p).MinBy(c => Math.Abs(c - x)), 10);
    }

    private static bool IsServiceEntry(ClassicAnalysisRow r) => FolderEntryStream.IsEntry(r.Stream) && r.Description == Description;

    /// <summary>The entry for an instrument: centred on its last close, scaled to its last year; null without prices.</summary>
    private static byte[]? Stream(PriceStore store, Instrument i, string idsKey, DateOnly today)
    {
        var year = store.GetDailyBars(i.Symbol, today.AddDays(-365), today);
        var last = year.LastOrDefault(b => b.Close is not null);
        if (last is null) return null;
        var range = (double)(year.Max(b => b.High) - year.Min(b => b.Low));
        return FolderEntryStream.Build(idsKey, last.Date, (double)last.Close!.Value, NiceScale(range));
    }

    private static FolderRecord Load(string? json)
    {
        if (json is null) return new FolderRecord();
        try { return JsonSerializer.Deserialize<FolderRecord>(json) ?? new FolderRecord(); }
        catch (JsonException) { return new FolderRecord(); }
    }
}
