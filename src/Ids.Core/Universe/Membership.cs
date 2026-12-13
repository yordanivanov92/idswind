using System.Text.Json;
using Ids.Core.Store;

namespace Ids.Core.Universe;

/// <summary>Which index each share is in, from the service's latest constituent list (store meta
/// <c>universe.last</c>): symbol → FTSE100, FTSE250 or Former. Empty before there is a list.</summary>
public static class Membership
{
    public const string Ftse100 = "FTSE100", Ftse250 = "FTSE250";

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
}
