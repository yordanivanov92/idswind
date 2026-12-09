using System.Globalization;
using Ids.Core.Model;
using Microsoft.Data.Sqlite;

namespace Ids.Core.Store;

/// <summary>
/// The service's own price store (SQLite, WAL). Source of truth for the classic adapter and for phase B.
/// Prices are stored as invariant-culture TEXT so decimals round-trip exactly. Thread-safe (one connection, locked).
/// </summary>
public sealed class PriceStore : IDisposable
{
    private readonly SqliteConnection _db;
    private readonly Lock _lock = new();

    public PriceStore(string dbPath)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(dbPath))!);
        _db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = dbPath }.ToString());
        _db.Open();
        Exec("PRAGMA journal_mode=WAL;");
        Exec("""
            CREATE TABLE IF NOT EXISTS instruments(
              symbol TEXT PRIMARY KEY, name TEXT NOT NULL, kind TEXT NOT NULL, currency TEXT NOT NULL,
              ids_key TEXT, history_from TEXT, active INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS daily(
              symbol TEXT NOT NULL, date TEXT NOT NULL, open TEXT, high TEXT NOT NULL, low TEXT NOT NULL,
              close TEXT, volume INTEGER, PRIMARY KEY(symbol, date)) WITHOUT ROWID;
            CREATE TABLE IF NOT EXISTS splits(
              symbol TEXT NOT NULL, date TEXT NOT NULL, numerator TEXT NOT NULL, denominator TEXT NOT NULL,
              PRIMARY KEY(symbol, date)) WITHOUT ROWID;
            CREATE TABLE IF NOT EXISTS intraday(
              symbol TEXT NOT NULL, time INTEGER NOT NULL, open TEXT NOT NULL, high TEXT NOT NULL,
              low TEXT NOT NULL, close TEXT NOT NULL, PRIMARY KEY(symbol, time)) WITHOUT ROWID;
            CREATE TABLE IF NOT EXISTS held_days(
              symbol TEXT NOT NULL, date TEXT NOT NULL, reason TEXT NOT NULL, PRIMARY KEY(symbol, date)) WITHOUT ROWID;
            CREATE TABLE IF NOT EXISTS meta(key TEXT PRIMARY KEY, value TEXT NOT NULL);
            """);
    }

    public void Dispose() => _db.Dispose();

    // ---- instruments ----

    public void UpsertInstrument(Instrument i) => Exec("""
        INSERT INTO instruments(symbol, name, kind, currency, ids_key, history_from, active)
        VALUES($s, $n, $k, $c, $ids, $hf, $a)
        ON CONFLICT(symbol) DO UPDATE SET name=$n, kind=$k, currency=$c, ids_key=$ids, history_from=$hf, active=$a;
        """, ("$s", i.Symbol), ("$n", i.Name), ("$k", i.Kind), ("$c", i.Currency), ("$ids", i.IdsKey),
        ("$hf", D(i.HistoryFrom)), ("$a", i.Active ? 1 : 0));

    public IReadOnlyList<Instrument> GetInstruments() => Query(
        "SELECT symbol, name, kind, currency, ids_key, history_from, active FROM instruments ORDER BY rowid",
        r => new Instrument(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3),
            r.IsDBNull(4) ? null : r.GetString(4), ND(r, 5), r.GetInt64(6) != 0));

    // ---- daily bars ----

    public void UpsertDailyBars(string symbol, IReadOnlyList<DailyBar> bars)
    {
        lock (_lock)
        {
            using var tx = _db.BeginTransaction();
            InsertDaily(symbol, bars, tx);
            tx.Commit();
        }
    }

    public void ReplaceDailyBars(string symbol, IReadOnlyList<DailyBar> bars)
    {
        lock (_lock)
        {
            using var tx = _db.BeginTransaction();
            using (var del = Cmd("DELETE FROM daily WHERE symbol=$s", tx, ("$s", symbol))) del.ExecuteNonQuery();
            InsertDaily(symbol, bars, tx);
            tx.Commit();
        }
    }

    private void InsertDaily(string symbol, IReadOnlyList<DailyBar> bars, SqliteTransaction tx)
    {
        using var cmd = Cmd("""
            INSERT INTO daily(symbol, date, open, high, low, close, volume) VALUES($s, $d, $o, $h, $l, $c, $v)
            ON CONFLICT(symbol, date) DO UPDATE SET open=$o, high=$h, low=$l, close=$c, volume=$v;
            """, tx, ("$s", symbol), ("$d", null), ("$o", null), ("$h", null), ("$l", null), ("$c", null), ("$v", null));
        foreach (var b in bars)
        {
            cmd.Parameters["$d"].Value = D(b.Date);
            cmd.Parameters["$o"].Value = (object?)M(b.Open) ?? DBNull.Value;
            cmd.Parameters["$h"].Value = M(b.High);
            cmd.Parameters["$l"].Value = M(b.Low);
            cmd.Parameters["$c"].Value = (object?)M(b.Close) ?? DBNull.Value;
            cmd.Parameters["$v"].Value = (object?)b.Volume ?? DBNull.Value;
            cmd.ExecuteNonQuery();
        }
    }

    public IReadOnlyList<DailyBar> GetDailyBars(string symbol, DateOnly? from = null, DateOnly? to = null) => Query(
        "SELECT date, open, high, low, close, volume FROM daily WHERE symbol=$s AND date >= $f AND date <= $t ORDER BY date",
        r => new DailyBar(ND(r, 0)!.Value, NM(r, 1), M(r.GetString(2)), M(r.GetString(3)), NM(r, 4),
            r.IsDBNull(5) ? null : r.GetInt64(5)),
        ("$s", symbol), ("$f", D(from ?? DateOnly.MinValue)), ("$t", D(to ?? DateOnly.MaxValue)));

    public DateOnly? GetLastDailyDate(string symbol) =>
        Query("SELECT max(date) FROM daily WHERE symbol=$s", r => ND(r, 0), ("$s", symbol)).Single();

    public DateOnly? GetFirstDailyDate(string symbol) =>
        Query("SELECT min(date) FROM daily WHERE symbol=$s", r => ND(r, 0), ("$s", symbol)).Single();

    // ---- splits ----

    public void UpsertSplits(string symbol, IReadOnlyList<SplitEvent> splits)
    {
        foreach (var s in splits)
            Exec("""
                INSERT INTO splits(symbol, date, numerator, denominator) VALUES($s, $d, $n, $den)
                ON CONFLICT(symbol, date) DO UPDATE SET numerator=$n, denominator=$den;
                """, ("$s", symbol), ("$d", D(s.Date)), ("$n", M(s.Numerator)), ("$den", M(s.Denominator)));
    }

    public IReadOnlyList<SplitEvent> GetSplits(string symbol) => Query(
        "SELECT date, numerator, denominator FROM splits WHERE symbol=$s ORDER BY date",
        r => new SplitEvent(ND(r, 0)!.Value, M(r.GetString(1)), M(r.GetString(2))), ("$s", symbol));

    // ---- intraday ----

    public void ReplaceIntraday(string symbol, IReadOnlyList<IntradayBar> bars)
    {
        lock (_lock)
        {
            using var tx = _db.BeginTransaction();
            using (var del = Cmd("DELETE FROM intraday WHERE symbol=$s", tx, ("$s", symbol))) del.ExecuteNonQuery();
            foreach (var b in bars)
                using (var ins = Cmd("INSERT OR REPLACE INTO intraday(symbol, time, open, high, low, close) VALUES($s, $t, $o, $h, $l, $c)",
                           tx, ("$s", symbol), ("$t", b.Time.ToUnixTimeSeconds()), ("$o", M(b.Open)), ("$h", M(b.High)),
                           ("$l", M(b.Low)), ("$c", M(b.Close))))
                    ins.ExecuteNonQuery();
            tx.Commit();
        }
    }

    public IReadOnlyList<IntradayBar> GetIntraday(string symbol) => Query(
        "SELECT time, open, high, low, close FROM intraday WHERE symbol=$s ORDER BY time",
        r => new IntradayBar(DateTimeOffset.FromUnixTimeSeconds(r.GetInt64(0)), M(r.GetString(1)), M(r.GetString(2)),
            M(r.GetString(3)), M(r.GetString(4))), ("$s", symbol));

    // ---- held-back days ----

    public void AddHeldDay(string symbol, DateOnly date, string reason) => Exec("""
        INSERT INTO held_days(symbol, date, reason) VALUES($s, $d, $r)
        ON CONFLICT(symbol, date) DO UPDATE SET reason=$r;
        """, ("$s", symbol), ("$d", D(date)), ("$r", reason));

    public IReadOnlyList<(DateOnly Date, string Reason)> GetHeldDays(string symbol) => Query(
        "SELECT date, reason FROM held_days WHERE symbol=$s ORDER BY date",
        r => (ND(r, 0)!.Value, r.GetString(1)), ("$s", symbol));

    public void RemoveHeldDay(string symbol, DateOnly date) =>
        Exec("DELETE FROM held_days WHERE symbol=$s AND date=$d", ("$s", symbol), ("$d", D(date)));

    public void ClearHeldDays(string symbol) => Exec("DELETE FROM held_days WHERE symbol=$s", ("$s", symbol));

    // ---- meta ----

    /// <summary>Changes whenever another connection (the price service) commits to the store.</summary>
    public long DataVersion() => Query("PRAGMA data_version", r => r.GetInt64(0)).Single();

    public string? GetMeta(string key) =>
        Query("SELECT value FROM meta WHERE key=$k", r => r.GetString(0), ("$k", key)).SingleOrDefault();

    public void SetMeta(string key, string value) =>
        Exec("INSERT INTO meta(key, value) VALUES($k, $v) ON CONFLICT(key) DO UPDATE SET value=$v", ("$k", key), ("$v", value));

    public void DeleteMeta(string key) => Exec("DELETE FROM meta WHERE key=$k", ("$k", key));

    // ---- helpers ----

    private static string D(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static string? D(DateOnly? d) => d is { } v ? D(v) : null;
    private static DateOnly? ND(SqliteDataReader r, int i) =>
        r.IsDBNull(i) ? null : DateOnly.ParseExact(r.GetString(i), "yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static string M(decimal m) => m.ToString(CultureInfo.InvariantCulture);
    private static string? M(decimal? m) => m is { } v ? M(v) : null;
    private static decimal M(string s) => decimal.Parse(s, NumberStyles.Number, CultureInfo.InvariantCulture);
    private static decimal? NM(SqliteDataReader r, int i) => r.IsDBNull(i) ? null : M(r.GetString(i));

    private SqliteCommand Cmd(string sql, SqliteTransaction? tx, params (string Name, object? Value)[] ps)
    {
        var cmd = _db.CreateCommand();
        cmd.CommandText = sql;
        cmd.Transaction = tx;
        foreach (var (n, v) in ps) cmd.Parameters.AddWithValue(n, v ?? DBNull.Value);
        return cmd;
    }

    private void Exec(string sql, params (string Name, object? Value)[] ps)
    {
        lock (_lock)
        {
            using var cmd = Cmd(sql, null, ps);
            cmd.ExecuteNonQuery();
        }
    }

    private List<T> Query<T>(string sql, Func<SqliteDataReader, T> map, params (string Name, object? Value)[] ps)
    {
        lock (_lock)
        {
            using var cmd = Cmd(sql, null, ps);
            using var r = cmd.ExecuteReader();
            var list = new List<T>();
            while (r.Read()) list.Add(map(r));
            return list;
        }
    }
}
