using Ids.Classic.Paradox;

namespace Ids.Classic.Tests;

/// <summary>Locates the client's original IDS data (never committed) for read-only tests.</summary>
public static class TestData
{
    public static string Root
    {
        get
        {
            var env = Environment.GetEnvironmentVariable("IDS_DATA_DIR");
            if (!string.IsNullOrEmpty(env)) return env;
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "IdsPriceService.sln")))
                dir = dir.Parent;
            return dir == null ? ".local/idswin" : Path.Combine(dir.FullName, ".local", "idswin");
        }
    }

    public static string Path_(string relative) => Path.Combine(Root, relative);

    public static void RequireData() =>
        Assert.SkipUnless(Directory.Exists(Path.Combine(Root, "shared")), $"IDS data not found at {Root}");

    public static IReadOnlyDictionary<string, object?> Row(string table, string keyField, string key) =>
        ParadoxTable.Open(Path_(table)).Records().Single(r => (string?)r[keyField] == key);
}
