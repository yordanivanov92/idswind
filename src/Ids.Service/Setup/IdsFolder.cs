using System.IO.Compression;
using Ids.Classic.Db;
using Ids.Classic.Safety;

namespace Ids.Service.Setup;

public enum IdsFolderState { Absent, Empty, Ids, Foreign }

/// <summary>
/// Puts the carried IDS Charting folder in place (setup spec 6.1 and 6.6). The client's data is never mixed with
/// the original: IDS is unpacked only where nothing is, and "start again" swaps whole data folders after a backup.
/// Every unpack goes to a ".unpacking" folder first and is renamed when complete, so an interrupted run leaves
/// either the old folder or nothing, never half of one.
/// </summary>
public static class IdsFolder
{
    public const string Program = "IdsWinV2.exe";
    public static readonly string[] DataFolders = ["Shared", "Private.V20"];
    private const string Unpacking = ".unpacking";

    public static IdsFolderState Inspect(string folder)
    {
        if (!Directory.Exists(folder)) return IdsFolderState.Absent;
        if (File.Exists(Path.Combine(folder, Program))) return IdsFolderState.Ids;
        return Directory.EnumerateFileSystemEntries(folder).Any() ? IdsFolderState.Foreign : IdsFolderState.Empty;
    }

    /// <summary>Unpacks the IDS folder (the zip holds its contents) into an absent or empty <paramref name="folder"/>.</summary>
    public static void Unpack(Stream zip, string folder)
    {
        var state = Inspect(folder);
        if (state is not (IdsFolderState.Absent or IdsFolderState.Empty))
            throw new InvalidOperationException(state == IdsFolderState.Ids
                ? $"{folder} already holds IDS Charting; it is left as it is"
                : $"{folder} holds something other than IDS Charting; move it away first");
        var temp = folder.TrimEnd('\\', '/') + Unpacking;
        if (Directory.Exists(temp)) Directory.Delete(temp, true);
        using (var archive = new ZipArchive(zip, ZipArchiveMode.Read, leaveOpen: true))
            archive.ExtractToDirectory(temp);
        if (state == IdsFolderState.Empty) Directory.Delete(folder);
        Directory.Move(temp, folder);
    }

    /// <summary>
    /// Backs up Shared and Private.V20, then replaces them with the originals from the zip. Other files stay.
    /// The price store needs no change: on an original folder, StartingDataCheck marks every instrument to be
    /// written in full again. Returns the backup's path.
    /// </summary>
    public static string StartAgain(Stream zip, string folder, string backupsDir, DateTimeOffset now)
    {
        if (Inspect(folder) != IdsFolderState.Ids) throw new InvalidOperationException($"{folder} does not hold IDS Charting");
        var backup = BackupService.CreateZip(folder, backupsDir, now: now);
        using var archive = new ZipArchive(zip, ZipArchiveMode.Read, leaveOpen: true);
        foreach (var name in DataFolders)
        {
            var target = ClassicPaths.Resolve(folder, name);     // the existing folder, whatever its case
            var temp = target + Unpacking;
            if (Directory.Exists(temp)) Directory.Delete(temp, true);
            Directory.CreateDirectory(temp);
            var entries = archive.Entries.Where(e => e.FullName.Replace('\\', '/') is var n
                && n.StartsWith(name + "/", StringComparison.OrdinalIgnoreCase) && !n.EndsWith('/')).ToList();
            if (entries.Count == 0) throw new InvalidDataException($"the carried IDS folder has no {name}");
            foreach (var e in entries)
            {
                var dest = Path.Combine(temp, e.FullName.Replace('\\', '/')[(name.Length + 1)..]);
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                e.ExtractToFile(dest);
            }
            var old = target + ".old";
            if (Directory.Exists(old)) Directory.Delete(old, true);
            if (Directory.Exists(target)) Directory.Move(target, old);
            Directory.Move(temp, target);
            if (Directory.Exists(old)) Directory.Delete(old, true);
        }
        return backup;
    }
}
