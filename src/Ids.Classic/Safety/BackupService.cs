using System.Globalization;
using System.IO.Compression;
using Ids.Classic.Db;

namespace Ids.Classic.Safety;

/// <summary>
/// Spec 7.4: a zip of the classic tables (Shared\ and Private.V20\) before every write session; the newest
/// <c>keep</c> are kept, and so is the oldest, which holds the tables as they were before the service first
/// wrote to them. Files are read with sharing, so IdsWinV2 may be open. Paradox lock files are skipped:
/// a restored lock file would block the program.
/// </summary>
public static class BackupService
{
    public const string Prefix = "ids-backup-";
    private const string Stamp = "yyyyMMdd-HHmmss";

    public static string CreateZip(string idsRoot, string backupDir, int keep = 10, DateTimeOffset? now = null)
    {
        if (keep < 1) throw new ArgumentOutOfRangeException(nameof(keep), "keep at least one backup");
        Directory.CreateDirectory(backupDir);
        var stamp = (now ?? DateTimeOffset.Now).ToString(Stamp, CultureInfo.InvariantCulture);
        var path = Path.Combine(backupDir, $"{Prefix}{stamp}.zip");
        for (int n = 2; File.Exists(path); n++) path = Path.Combine(backupDir, $"{Prefix}{stamp}-{n}.zip");

        var temp = path + ".partial";
        using (var zip = ZipFile.Open(temp, ZipArchiveMode.Create))
        {
            foreach (var folder in new[] { ClassicPaths.Resolve(idsRoot, "Shared"), ClassicPaths.Resolve(idsRoot, "Private.V20") })
            {
                if (!Directory.Exists(folder)) throw new DirectoryNotFoundException($"IDS folder not found: {folder}");
                foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
                {
                    if (IsLockFile(file)) continue;
                    var entry = zip.CreateEntry(Path.GetRelativePath(idsRoot, file).Replace('\\', '/'), CompressionLevel.Optimal);
                    entry.LastWriteTime = File.GetLastWriteTime(file);
                    using var src = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    using var dst = entry.Open();
                    src.CopyTo(dst);
                }
            }
        }
        File.Move(temp, path);
        Prune(backupDir, keep);
        return path;
    }

    /// <summary>Backups newest first.</summary>
    public static IReadOnlyList<string> List(string backupDir) =>
        Directory.Exists(backupDir)
            // by name without ".zip", so a same-second "...-2" sorts newer than "..."
            ? Directory.EnumerateFiles(backupDir, Prefix + "*.zip")
                .OrderByDescending(f => Path.GetFileNameWithoutExtension(f), StringComparer.Ordinal).ToList()
            : [];

    private static void Prune(string backupDir, int keep)
    {
        var all = List(backupDir);
        foreach (var old in all.Skip(keep).SkipLast(1)) File.Delete(old);   // the oldest stays: see the summary
        foreach (var partial in Directory.EnumerateFiles(backupDir, Prefix + "*.zip.partial")) File.Delete(partial);
    }

    private static bool IsLockFile(string file) =>
        Path.GetExtension(file).Equals(".LCK", StringComparison.OrdinalIgnoreCase)
        || Path.GetFileName(file).Equals("PDOXUSRS.NET", StringComparison.OrdinalIgnoreCase);
}
