using System.Globalization;
using Ids.Classic.Analyses;
using Ids.Classic.Bde;
using Ids.Classic.Db;

namespace IdsTool;

/// <summary>
/// Spike S4 on the bench: adds a folder (unless one of that name exists) and one entry that should open an
/// instrument's daily chart. Windows x86 only (BDE).
/// usage: IdsTool folder-entry &lt;IDS folder&gt; &lt;folder name&gt; &lt;IDS key&gt; [upto yyyy-mm-dd] [price] [scale]
///        IdsTool folder-entry &lt;IDS folder&gt; --delete &lt;window no.&gt;
/// </summary>
internal static class FolderEntryCommand
{
    public static int Run(string[] a)
    {
        if (a.Length < 4)
        {
            Console.Error.WriteLine("usage: IdsTool folder-entry <IDS folder> <folder name> <IDS key> [upto yyyy-mm-dd] [price] [scale]");
            return 2;
        }
        var (root, folderName, key) = (a[1], a[2], a[3]);
        using var db = new BdeClassicDatabase(root);
        if (folderName == "--delete")
        {
            var row = db.AllAnalyses().Single(r => r.WindowNo == int.Parse(key, CultureInfo.InvariantCulture));
            Console.WriteLine(db.DeleteAnalysis(row) ? $"entry {row.WindowNo} deleted" : $"entry {row.WindowNo} changed since it was read: kept");
            return 0;
        }
        var history = db.GetHistory(key) ?? throw new ArgumentException($"{key} is not in History.DB");
        var upto = a.Length > 4 && a[4] != "-" ? DateOnly.ParseExact(a[4], "yyyy-MM-dd", CultureInfo.InvariantCulture) : history.Updated;
        var price = a.Length > 5 ? double.Parse(a[5], CultureInfo.InvariantCulture) : (history.HighestPrice + history.LowestPrice) / 2;
        var scale = a.Length > 6 ? double.Parse(a[6], CultureInfo.InvariantCulture) : Math.Max(0.01, (history.HighestPrice - history.LowestPrice) / 20);

        var folder = db.Folders().FirstOrDefault(f => f.Value == folderName).Key;
        if (folder == 0)
        {
            folder = db.InsertFolder(folderName);
            Console.WriteLine($"folder \"{folderName}\" added as key {folder}");
        }
        var stream = FolderEntryStream.Build(key, upto, price, scale);
        var window = db.InsertAnalysis(new ClassicAnalysisRow(0, folder, key, DateTime.Now, stream,
            "Daily chart (IDS Price Service)", history.Title));
        Console.WriteLine($"entry {window} in folder {folder}: {history.Title} ({key}), upto {upto:yyyy-MM-dd}, price {price}, scale {scale}");
        return 0;
    }
}
