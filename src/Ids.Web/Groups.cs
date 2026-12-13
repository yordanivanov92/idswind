using Ids.Core.Model;
using Ids.Core.Store;

namespace Ids.Web;

/// <summary>Which list an instrument is shown in: Indices, FTSE 100, FTSE 250, ETFs or Other (milestone 2 §2.2).</summary>
public static class Groups
{
    public const string Indices = "Indices", Ftse100 = "FTSE 100", Ftse250 = "FTSE 250", Etfs = "ETFs", Other = "Other";

    /// <summary>Symbol → source (FTSE100/FTSE250/Former) from the service's latest constituent list; empty before it has one.</summary>
    public static IReadOnlyDictionary<string, string> FromStore(PriceStore store) => Ids.Core.Universe.Membership.FromStore(store);

    public static string Of(Instrument i, IReadOnlyDictionary<string, string> sources) => i.Kind switch
    {
        "Index" => Indices,
        "ETF" => Etfs,
        _ => sources.GetValueOrDefault(i.Symbol) switch { "FTSE100" => Ftse100, "FTSE250" => Ftse250, _ => Other },
    };
}
