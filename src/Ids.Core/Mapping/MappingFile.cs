using System.Globalization;
using System.Text;

namespace Ids.Core.Mapping;

/// <summary>One reviewed decision: link a Yahoo symbol to an existing IDS key, or treat it as new.</summary>
public sealed record MappingEntry(string Symbol, string? IdsKey, string Decision /* link | new */, decimal? Ratio, string Note)
{
    public bool IsLink => Decision == MappingFile.Link;
}

/// <summary>
/// <c>mapping.csv</c>: <c>symbol,ids_key,decision,ratio,note</c>, RFC 4180 quoting (IDS keys contain a
/// comma), '#' comment lines. Curated by hand and reviewed before the first backfill (spec 7.3).
/// </summary>
public static class MappingFile
{
    public const string Link = "link", New = "new";
    private const string Header = "symbol,ids_key,decision,ratio,note";

    public static IReadOnlyDictionary<string, MappingEntry> Load(string path)
    {
        var result = new Dictionary<string, MappingEntry>(StringComparer.OrdinalIgnoreCase);
        var linkedKeys = new Dictionary<string, string>();
        int lineNo = 0;
        bool header = false;
        foreach (var line in File.ReadLines(path))
        {
            lineNo++;
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var f = SplitCsv(line);
            if (!header)
            {
                if (string.Join(',', f).Trim() != Header) throw Bad(lineNo, $"expected the header '{Header}'");
                header = true;
                continue;
            }
            if (f.Count != 5) throw Bad(lineNo, $"expected 5 columns, found {f.Count}");
            var (symbol, key, decision, ratioText, note) = (f[0].Trim(), Empty(f[1]), f[2].Trim().ToLowerInvariant(), f[3].Trim(), f[4]);
            if (symbol.Length == 0) throw Bad(lineNo, "empty symbol");
            if (decision is not (Link or New)) throw Bad(lineNo, $"decision must be '{Link}' or '{New}', not '{f[2]}'");
            if (decision == Link && key is null) throw Bad(lineNo, "link needs an IDS key");
            decimal? ratio = null;
            if (ratioText.Length > 0)
            {
                if (!decimal.TryParse(ratioText, NumberStyles.Number, CultureInfo.InvariantCulture, out var r) || r <= 0)
                    throw Bad(lineNo, $"ratio '{ratioText}' is not a positive number");
                ratio = r;
            }
            if (decision == Link && key is not null)
            {
                if (linkedKeys.TryGetValue(key, out var other))
                    throw Bad(lineNo, $"IDS key {key} is already linked to {other}");
                linkedKeys[key] = symbol;
            }
            if (!result.TryAdd(symbol, new MappingEntry(symbol, key, decision, ratio, note)))
                throw Bad(lineNo, $"{symbol} appears twice");
        }
        return result;
    }

    public static void Save(string path, IEnumerable<MappingEntry> entries, string? comment = null)
    {
        var sb = new StringBuilder();
        if (comment is not null)
            foreach (var c in comment.Split('\n')) sb.Append("# ").Append(c.TrimEnd()).Append('\n');
        sb.Append(Header).Append('\n');
        foreach (var e in entries)
        {
            sb.Append(Quote(e.Symbol)).Append(',').Append(Quote(e.IdsKey ?? "")).Append(',').Append(e.Decision).Append(',')
              .Append(e.Ratio?.ToString(CultureInfo.InvariantCulture) ?? "").Append(',').Append(Quote(e.Note)).Append('\n');
        }
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
    }

    private static FormatException Bad(int line, string what) => new($"mapping file line {line}: {what}");

    private static string? Empty(string s) => s.Trim().Length == 0 ? null : s.Trim();

    private static string Quote(string s) =>
        s.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;

    internal static List<string> SplitCsv(string line)
    {
        var fields = new List<string>();
        var cur = new StringBuilder();
        bool quoted = false;
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < line.Length && line[i + 1] == '"') { cur.Append('"'); i++; }
                else if (c == '"') quoted = false;
                else cur.Append(c);
            }
            else if (c == '"') quoted = true;
            else if (c == ',') { fields.Add(cur.ToString()); cur.Clear(); }
            else if (c != '\r') cur.Append(c);
        }
        fields.Add(cur.ToString());
        return fields;
    }
}
