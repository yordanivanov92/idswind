using System.Text.Json;

namespace Ids.Service;

/// <summary>
/// The IDS Charts this Windows user's tray app is serving: its port and an id chosen at each start. Kept in
/// charts.json in the user's own folder, so the IDS Charts shortcut opens this user's charts, never another user's on
/// the same PC (localhost is shared by everyone on it).
/// </summary>
public sealed record ChartsInstance(int Port, string Id)
{
    public const int FirstPort = Ids.Web.WebOptions.DefaultPort, Count = 20;

    public static string PathIn(ServicePaths paths) => Path.Combine(paths.Root, "charts.json");

    /// <summary>The ports to try, in order: only the one set in settings.json, or else last time's port (so the
    /// address, and the page's saved settings, stay the same) and then the rest of the range.</summary>
    public static IReadOnlyList<int> Candidates(int? configured, ChartsInstance? last)
    {
        if (configured is { } fixedPort) return [fixedPort];
        var range = Enumerable.Range(FirstPort, Count).ToList();
        if (last is not null && range.Remove(last.Port)) range.Insert(0, last.Port);
        return range;
    }

    /// <summary>The recorded instance; null when there is none or the file cannot be read.</summary>
    public static ChartsInstance? Load(string path)
    {
        try
        {
            var i = JsonSerializer.Deserialize<ChartsInstance>(File.ReadAllText(path));
            return i is { Port: > 0 and < 65536, Id.Length: > 0 } ? i : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    /// <summary>Written whole (a reader never sees half a file).</summary>
    public void Save(string path)
    {
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(this));
        File.Move(temp, path, overwrite: true);
    }
}
