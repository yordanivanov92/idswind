using System.Text.Json;
using Ids.Core.Store;
using Microsoft.Extensions.Logging;

namespace Ids.Core.Universe;

/// <summary>
/// Indices + FTSE 100 + FTSE 250 (English Wikipedia, re-read weekly) + the ETF list (re-read every call).
/// Constituents that leave the indices stay in the universe and keep updating; ETFs removed from the
/// list are dropped. The last good constituent list is kept in the store (meta <c>universe.last</c>).
/// </summary>
public sealed class UniverseProvider(HttpClient http, PriceStore store, string etfListPath, TimeProvider clock, ILogger log)
{
    public const string Ftse100Url = "https://en.wikipedia.org/wiki/FTSE_100_Index";
    public const string Ftse250Url = "https://en.wikipedia.org/wiki/FTSE_250_Index";
    public static readonly TimeSpan RefreshEvery = TimeSpan.FromDays(7);
    public const int Min100 = 90, Min250 = 240;
    private const string LastKey = "universe.last", RefreshedKey = "universe.refreshed";

    public async Task<IReadOnlyList<UniverseEntry>> GetAsync(CancellationToken ct)
    {
        var last = Load();
        var now = clock.GetUtcNow();
        var refreshed = store.GetMeta(RefreshedKey) is { } r ? DateTimeOffset.Parse(r, System.Globalization.CultureInfo.InvariantCulture) : (DateTimeOffset?)null;
        if (refreshed is null || now - refreshed.Value >= RefreshEvery)
        {
            try
            {
                var f100 = WikipediaConstituents.Parse(await Fetch(Ftse100Url, ct));
                var f250 = WikipediaConstituents.Parse(await Fetch(Ftse250Url, ct));
                if (f100.Count < Min100 || f250.Count < Min250)
                    throw new InvalidDataException($"Wikipedia lists {f100.Count} FTSE 100 and {f250.Count} FTSE 250 names (need {Min100}/{Min250})");
                var fresh = UniverseBuilder.Build(f100, f250, [], last);
                int joiners = fresh.Count(e => !last.Any(l => l.Symbol.Equals(e.Symbol, StringComparison.OrdinalIgnoreCase)));
                last = fresh.ToList();
                store.SetMeta(LastKey, JsonSerializer.Serialize(last));
                store.SetMeta(RefreshedKey, now.ToString("O", System.Globalization.CultureInfo.InvariantCulture));
                log.LogInformation("Universe refreshed: {Count} indices and stocks, {Joiners} new", last.Count, joiners);
            }
            catch (Exception e) when (e is HttpRequestException or InvalidDataException or TaskCanceledException && !ct.IsCancellationRequested)
            {
                if (last.Count == 0)
                    log.LogError("Universe: Wikipedia unavailable and no earlier list ({Reason}); only indices and ETFs this time", e.Message);
                else
                    log.LogWarning("Universe: keeping the last list of {Count} ({Reason})", last.Count, e.Message);
            }
        }

        var result = new List<UniverseEntry>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in UniverseBuilder.Indices.Concat(last).Concat(EtfList.Load(etfListPath)))
            if (seen.Add(e.Symbol)) result.Add(e);
        return result;
    }

    private List<UniverseEntry> Load()
    {
        var json = store.GetMeta(LastKey);
        return json is null ? [] : (JsonSerializer.Deserialize<List<UniverseEntry>>(json) ?? []).Where(e => e.Kind != "ETF").ToList();
    }

    private async Task<string> Fetch(string url, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.UserAgent.ParseAdd("IdsPriceService/1.0 (personal use; weekly index constituents)");
        using var resp = await http.SendAsync(req, ct);
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadAsStringAsync(ct);
    }
}
