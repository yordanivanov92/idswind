using System.Text.Json;
using Ids.Core.Model;
using Ids.Core.Store;

namespace Ids.Web;

/// <summary>Which list an instrument is shown in: Indices, FTSE 100, FTSE 250, ETFs or Other (milestone 2 §2.2).</summary>
public static class Groups
{
    public const string Indices = "Indices", Ftse100 = "FTSE 100", Ftse250 = "FTSE 250", Etfs = "ETFs", Other = "Other";

    /// <summary>Symbol → source (FTSE100/FTSE250) from the service's latest constituent list; empty before it has one.</summary>
    public static IReadOnlyDictionary<string, string> FromStore(PriceStore store)
    {
        var json = store.GetMeta("universe.last");
        if (json is null) return new Dictionary<string, string>();
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.EnumerateArray()
                .Where(e => e.TryGetProperty("Symbol", out _) && e.TryGetProperty("Source", out _))
                .GroupBy(e => e.GetProperty("Symbol").GetString()!, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First().GetProperty("Source").GetString() ?? "", StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { return new Dictionary<string, string>(); }
    }

    public static string Of(Instrument i, IReadOnlyDictionary<string, string> sources) => i.Kind switch
    {
        "Index" => Indices,
        "ETF" => Etfs,
        _ => sources.GetValueOrDefault(i.Symbol) switch { "FTSE100" => Ftse100, "FTSE250" => Ftse250, _ => Other },
    };
}
