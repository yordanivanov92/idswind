using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;

namespace Ids.Core.Universe;

/// <summary>An instrument the service keeps current. Kind: Index/Stock/ETF. Source: Index/FTSE100/FTSE250/ETF, or Former for a
/// share no longer in either index.</summary>
public sealed record UniverseEntry(string Symbol, string Name, string Kind, string Source);

/// <summary>Reads the constituents table of an English Wikipedia FTSE index article.</summary>
public static partial class WikipediaConstituents
{
    public static IReadOnlyList<(string Name, string Epic)> Parse(string html)
    {
        var doc = new HtmlParser().ParseDocument(html);
        var table = doc.GetElementById("constituents") is { LocalName: "table" } byId && TickerColumn(byId) >= 0
            ? byId
            : doc.QuerySelectorAll("table.wikitable").FirstOrDefault(t => TickerColumn(t) >= 0);
        if (table == null) return [];

        int tickerCol = TickerColumn(table);
        var headers = HeaderCells(table);
        int nameCol = headers.FindIndex(h => h.Contains("Company", StringComparison.OrdinalIgnoreCase));
        if (nameCol < 0) nameCol = 0;

        var result = new List<(string, string)>();
        foreach (var row in table.QuerySelectorAll("tr"))
        {
            var cells = row.Children.Where(c => c.LocalName is "td" or "th").ToList();
            if (cells.Count <= Math.Max(tickerCol, nameCol) || cells.All(c => c.LocalName == "th")) continue;
            string name = Text(cells[nameCol]), epic = Text(cells[tickerCol]);
            if (epic.Length == 0 || name.Length == 0) continue;
            result.Add((name, epic));
        }
        return result;
    }

    private static List<string> HeaderCells(IElement table) =>
        table.QuerySelector("tr")?.Children.Select(Text).ToList() ?? [];

    private static int TickerColumn(IElement table) =>
        HeaderCells(table).FindIndex(h =>
            h.Contains("Ticker", StringComparison.OrdinalIgnoreCase) || h.Contains("EPIC", StringComparison.OrdinalIgnoreCase));

    /// <summary>Cell text without footnote markers, whitespace collapsed.</summary>
    private static string Text(IElement cell)
    {
        var copy = (IElement)cell.Clone();
        foreach (var sup in copy.QuerySelectorAll("sup").ToList()) sup.Remove();
        var text = Spaces().Replace(copy.TextContent, " ").Trim();
        return Footnote().Replace(text, "").Trim();
    }

    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();
    [GeneratedRegex(@"\[[^\]]*\]")] private static partial Regex Footnote();
}

public static class Epic
{
    /// <summary>LSE EPIC to Yahoo symbol: trailing dots dropped, inner dots become dashes, ".L" appended.</summary>
    public static string ToYahoo(string epic)
    {
        var e = epic.Trim().ToUpperInvariant().TrimEnd('.');
        return e.Replace('.', '-') + ".L";
    }
}

/// <summary>The user-editable ETF list: one <c>SYMBOL[,Name]</c> per line, <c>#</c> starts a comment.</summary>
public static class EtfList
{
    public static readonly IReadOnlyList<(string Symbol, string Name)> Defaults =
    [
        ("ISF.L", "iShares Core FTSE 100 UCITS ETF"),
        ("VMID.L", "Vanguard FTSE 250 UCITS ETF"),
        ("CSPX.L", "iShares Core S&P 500 UCITS ETF (USD)"),
        ("VWRL.L", "Vanguard FTSE All-World UCITS ETF"),
        ("IGLT.L", "iShares Core UK Gilts UCITS ETF"),
        ("SGLN.L", "iShares Physical Gold ETC"),
    ];

    public static IReadOnlyList<UniverseEntry> Load(string path)
    {
        if (!File.Exists(path))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            var lines = new List<string>
            {
                "# ETFs kept up to date by IDS Price Service.",
                "# One per line: Yahoo symbol, optionally followed by a comma and a name.",
                "# London-listed symbols end in .L. Lines starting with # are ignored.",
            };
            lines.AddRange(Defaults.Select(d => $"{d.Symbol}, {d.Name}"));
            File.WriteAllLines(path, lines);
        }

        var result = new List<UniverseEntry>();
        foreach (var raw in File.ReadAllLines(path))
        {
            var line = raw.Split('#', 2)[0].Trim();
            if (line.Length == 0) continue;
            var parts = line.Split(',', 2);
            var symbol = parts[0].Trim().ToUpperInvariant();
            if (symbol.Length == 0) continue;
            var name = parts.Length > 1 && parts[1].Trim().Length > 0 ? parts[1].Trim() : symbol;
            result.Add(new UniverseEntry(symbol, name, "ETF", "ETF"));
        }
        return result;
    }
}

public static class UniverseBuilder
{
    public static readonly IReadOnlyList<UniverseEntry> Indices =
    [
        new("^FTSE", "FTSE 100 Index", "Index", "Index"),
        new("^FTMC", "FTSE 250 Index", "Index", "Index"),
    ];

    /// <summary>Indices, FTSE 100, FTSE 250, ETFs, then earlier members no longer listed: leavers keep updating, with
    /// the source <c>Former</c> (no longer in either index).</summary>
    public static IReadOnlyList<UniverseEntry> Build(
        IReadOnlyList<(string Name, string Epic)> ftse100,
        IReadOnlyList<(string Name, string Epic)> ftse250,
        IReadOnlyList<UniverseEntry> etfs,
        IReadOnlyList<UniverseEntry> previous)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<UniverseEntry>();
        void Add(UniverseEntry e) { if (seen.Add(e.Symbol)) result.Add(e); }

        foreach (var i in Indices) Add(i);
        foreach (var (name, epic) in ftse100) Add(new(Epic.ToYahoo(epic), name, "Stock", "FTSE100"));
        foreach (var (name, epic) in ftse250) Add(new(Epic.ToYahoo(epic), name, "Stock", "FTSE250"));
        foreach (var e in etfs) Add(e);
        foreach (var p in previous) Add(p.Kind == "Stock" ? p with { Source = "Former" } : p);
        return result;
    }
}
