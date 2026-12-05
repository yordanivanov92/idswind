using System.Globalization;
using System.IO.Compression;
using System.Text;
using Ids.Classic.Db;
using Ids.Core.Store;

namespace Ids.Service;

/// <summary>"Export logs": the log files plus a summary of the store (instruments, last dates, held days,
/// service state) and the sizes of the IDS table files, in one zip, for sending when something goes wrong.
/// Prices themselves are not included.</summary>
public static class LogExport
{
    public static string Create(ServicePaths paths, PriceStore store, string destinationDir, DateTimeOffset now,
        string? idsFolder = null)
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
        if (idsFolder is not null) TableSizes(w, idsFolder);
        return zip;
    }

    private static void TableSizes(TextWriter w, string idsFolder)
    {
        w.WriteLine();
        w.WriteLine("IDS table file\tbytes");
        foreach (var folder in new[] { "Shared", "Private.V20" })
        {
            var dir = ClassicPaths.Resolve(idsFolder, folder);
            if (!Directory.Exists(dir)) { w.WriteLine($"{folder}\tnot found"); continue; }
            foreach (var f in Directory.EnumerateFiles(dir)
                .Where(f => Path.GetExtension(f).ToUpperInvariant() is ".DB" or ".MB")
                .Order(StringComparer.OrdinalIgnoreCase))
                w.WriteLine($"{Path.Combine(folder, Path.GetFileName(f))}\t{new FileInfo(f).Length.ToString("N0", CultureInfo.InvariantCulture)}");
        }
    }
}
