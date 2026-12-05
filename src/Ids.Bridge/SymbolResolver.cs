using Ids.Classic.Db;
using Ids.Core.Model;

namespace Ids.Bridge;

/// <summary>
/// Maps the symbol the program sends (the chart's symbols.DB "Reuters Symbol") to a store instrument:
/// a Yahoo symbol first (instruments registered by the service carry theirs), else the symbols.DB rows
/// with that Reuters symbol, through their IDS key (".FTSE" → MS,0002 → ^FTSE). Only instruments the
/// service still follows count: a stale chart must not get a tail drawn after its last day.
/// </summary>
public sealed class SymbolResolver
{
    private readonly Dictionary<string, string> _bySymbol = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string?> _byReuters = new(StringComparer.OrdinalIgnoreCase);

    public SymbolResolver(IReadOnlyList<Instrument> instruments, IReadOnlyList<ClassicSymbolRow> symbols)
    {
        var followed = instruments.Where(i => i.Active).ToList();
        foreach (var i in followed) _bySymbol[i.Symbol] = i.Symbol;
        var byKey = followed.Where(i => i.IdsKey is not null).GroupBy(i => i.IdsKey!).ToDictionary(g => g.Key, g => g.First().Symbol);
        foreach (var g in symbols.Where(r => !string.IsNullOrWhiteSpace(r.ReutersSymbol)).GroupBy(r => r.ReutersSymbol.Trim(), StringComparer.OrdinalIgnoreCase))
        {
            var targets = g.Select(r => byKey.GetValueOrDefault(r.IdsKey)).OfType<string>().Distinct().ToList();
            if (targets.Count > 0) _byReuters[g.Key] = targets.Count == 1 ? targets[0] : null; // null: ambiguous
        }
    }

    public string? Resolve(string requested)
    {
        var s = requested.Trim();
        if (s.Length == 0) return null;
        return _bySymbol.GetValueOrDefault(s) ?? _byReuters.GetValueOrDefault(s);
    }
}
