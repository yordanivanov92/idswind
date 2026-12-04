namespace Ids.Classic.Db;

/// <summary>Locates the classic tables. Windows paths are case-insensitive; on Linux (tests, bench) match case-insensitively.</summary>
public static class ClassicPaths
{
    public static string Shared(string idsRoot, string file) => Resolve(idsRoot, "Shared", file);
    public static string Private(string idsRoot, string file) => Resolve(idsRoot, "Private.V20", file);
    public static string DataTable(string market) => $"{market[..2]}_DATA";

    public static string Resolve(string root, params string[] parts)
    {
        var path = root;
        foreach (var part in parts)
        {
            var exact = Path.Combine(path, part);
            if (Directory.Exists(exact) || File.Exists(exact) || !Directory.Exists(path)) { path = exact; continue; }
            var match = Directory.EnumerateFileSystemEntries(path)
                .FirstOrDefault(e => string.Equals(Path.GetFileName(e), part, StringComparison.OrdinalIgnoreCase));
            path = match ?? exact;
        }
        return path;
    }
}
