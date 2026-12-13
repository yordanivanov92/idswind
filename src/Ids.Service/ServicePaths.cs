using System.Text.Json;

namespace Ids.Service;

/// <summary>%LOCALAPPDATA%\IDS Price Service: the store, logs, ETF list, settings and backups.</summary>
public sealed record ServicePaths(string Root)
{
    public static ServicePaths Default { get; } = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IDS Price Service"));

    public string Store => Path.Combine(Root, "prices.db");
    public string Logs => Path.Combine(Root, "logs");
    public string Etfs => Path.Combine(Root, "etfs.txt");
    public string Settings => Path.Combine(Root, "settings.json");
    public string Backups => Path.Combine(Root, "backups");
}

/// <summary>settings.json; every value is optional.</summary>
public sealed record ServiceSettings
{
    /// <summary>The IDS Charting folder (the program has C:\IDSWin built in).</summary>
    public string IdsFolder { get; init; } = @"C:\IDSWin";

    /// <summary>The Price Tails bridge port (IDS Charting's DDEServerURL is ":port/cgi-bin/cod3.pl").</summary>
    public int Port { get; init; } = Ids.Bridge.PriceTailsServer.DefaultPort;

    /// <summary>The instrument mapping; by default the mapping.csv shipped next to the program.</summary>
    public string? MappingFile { get; init; }

    /// <summary>IDS Charts, the modern charts page, on 127.0.0.1 at this port. Unset: the first free port from 18732
    /// (each Windows user on the PC gets their own; see <see cref="ChartsInstance"/>).</summary>
    public int? WebPort { get; init; }

    /// <summary>The "DDE Setup" menu command id, for PCs where IDS Charting's menu cannot be read (Wine: 118).</summary>
    public int? DdeSetupMenuId { get; init; }

    /// <summary>Set when settings.json could not be read (the defaults are used).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? LoadError { get; init; }

    public string Mapping => MappingFile ?? Path.Combine(AppContext.BaseDirectory, "mapping.csv");

    public static ServiceSettings Load(string path)
    {
        if (!File.Exists(path)) return new ServiceSettings();
        try
        {
            return JsonSerializer.Deserialize<ServiceSettings>(File.ReadAllText(path),
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip })
                ?? new ServiceSettings();
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            return new ServiceSettings { LoadError = e.Message };
        }
    }
}
