using Microsoft.Data.Sqlite;

namespace Ids.Web;

/// <summary>The app's own drawings, one JSON list per instrument, in drawings.db next to the price store (never in
/// the store itself or IDS Charting's tables).</summary>
internal sealed class DrawingsStore : IDisposable
{
    public const int MaxBytes = 256 * 1024;
    private readonly SqliteConnection _db;
    private readonly Lock _lock = new();

    public DrawingsStore(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        _db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path }.ToString());
        _db.Open();
        using var c = _db.CreateCommand();
        c.CommandText = "CREATE TABLE IF NOT EXISTS drawings(symbol TEXT PRIMARY KEY, json TEXT NOT NULL, saved TEXT NOT NULL);";
        c.ExecuteNonQuery();
    }

    public string Get(string symbol)
    {
        lock (_lock)
        {
            using var c = _db.CreateCommand();
            c.CommandText = "SELECT json FROM drawings WHERE symbol = $s";
            c.Parameters.AddWithValue("$s", symbol.ToUpperInvariant());
            return c.ExecuteScalar() as string ?? "[]";
        }
    }

    public void Put(string symbol, string json)
    {
        lock (_lock)
        {
            using var c = _db.CreateCommand();
            c.CommandText = "INSERT INTO drawings(symbol, json, saved) VALUES($s, $j, $t) ON CONFLICT(symbol) DO UPDATE SET json = $j, saved = $t";
            c.Parameters.AddWithValue("$s", symbol.ToUpperInvariant());
            c.Parameters.AddWithValue("$j", json);
            c.Parameters.AddWithValue("$t", DateTimeOffset.UtcNow.ToString("O"));
            c.ExecuteNonQuery();
        }
    }

    public void Dispose() => _db.Dispose();
}
