using System.Globalization;
using System.IO.Compression;
using System.Text;
using Ids.Core.Store;

namespace Ids.Service;

/// <summary>"Export logs": the log files plus a summary of the store (instruments, last dates, held days,
/// service state) in one zip, for sending when something goes wrong. Prices themselves are not included.</summary>
public static class LogExport
{
    public static string Create(ServicePaths paths, PriceStore store, string destinationDir, DateTimeOffset now)
    {
        Directory.CreateDirectory(destinationDir);
        var zip = Path.Combine(destinationDir, $"ids-price-service-logs-{now.ToString("yyyyMMdd-HHmm", CultureInfo.InvariantCulture)}.zip");
        using var archive = ZipFile.Open(zip, ZipArchiveMode.Create);
        if (Directory.Exists(paths.Logs))
            foreach (var f in Directory.GetFiles(paths.Logs, "*.log"))
            {
                using var src = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var dst = archive.CreateEntry("logs/" + Path.GetFileName(f)).Open();
                src.CopyTo(dst);
            }
        using var w = new StreamWriter(archive.CreateEntry("store-summary.txt").Open(), new UTF8Encoding(false));
        w.WriteLine($"IDS Price Service store summary, {now.ToString("u", CultureInfo.InvariantCulture)}");
        w.WriteLine();
        w.WriteLine("symbol\tIDS key\tname\tlast day\tactive\theld days");
        foreach (var i in store.GetInstruments().OrderBy(i => i.Symbol, StringComparer.Ordinal))
        {
            var held = store.GetHeldDays(i.Symbol);
            w.WriteLine(string.Join('\t', i.Symbol, i.IdsKey ?? "-", i.Name,
                store.GetLastDailyDate(i.Symbol)?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "-",
                i.Active ? "yes" : "no",
                string.Join("; ", held.Select(h => $"{h.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)} {h.Reason}"))));
        }
        w.WriteLine();
        foreach (var key in new[] { UpdateRunner.LastSessionKey, UpdateRunner.LastRunKey, "universe.refreshed" })
            if (store.GetMeta(key) is { } v) w.WriteLine($"{key} = {v}");
        return zip;
    }
}
