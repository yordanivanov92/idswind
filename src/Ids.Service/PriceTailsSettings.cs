namespace Ids.Service;

/// <summary>
/// Points IDS Charting's Price Tails at the local bridge (docs/spikes/S3-price-tails.md): Internet route,
/// host 127.0.0.1, the port at the start of the URL, Reuters symbols, this PC's price server.
/// The values found first are kept in the IdsPriceServiceBackup subkey, so uninstalling puts them back.
/// </summary>
public static class PriceTailsSettings
{
    public const string KeyPath = @"Software\Investment Data Services\Charting Software\Version 2.0";
    public const string BackupName = "IdsPriceServiceBackup";
    public const string PostData = "exchange=yahoo_europe&symbol=<SYMBOL>";

    /// <summary>Marks, in the backup, a value the key did not have.</summary>
    private const string Absent = "<absent>";

    public static IReadOnlyDictionary<string, object> Wanted(int port) => new Dictionary<string, object>
    {
        ["Use DDE or Internet"] = "Internet",
        ["DDEServerHostAddress"] = "127.0.0.1",
        ["DDEServerURL"] = $":{port}/cgi-bin/cod3.pl",
        ["Symbols Type"] = "Reuters",
        ["DCOM Server Machine"] = "",
        ["Price Tails"] = 1,   // without it every chart is blank
    };

    /// <summary>The values backed up and put back on uninstall. "Price Tails" is not one of them: without it every
    /// chart is blank, with or without IDS Price Service, so it stays at 1.</summary>
    private static IEnumerable<string> Touched => Wanted(0).Keys.Where(k => k != "Price Tails").Append("DDEPostData");

    public static void Apply(IRegistryKey ids, int port)
    {
        if (ids.OpenSubKey(BackupName) is null)
        {
            var backup = ids.CreateSubKey(BackupName);
            foreach (var name in Touched) backup.SetValue(name, ids.GetValue(name) ?? Absent);
        }
        foreach (var (name, value) in Wanted(port)) ids.SetValue(name, value);
        // The program puts the chart's symbol where <SYMBOL> is; without it the bridge gets no symbol.
        if (ids.GetValue("DDEPostData") is not string post || !post.Contains("<SYMBOL>", StringComparison.OrdinalIgnoreCase))
            ids.SetValue("DDEPostData", PostData);
    }

    /// <summary>Puts back the values found by the first <see cref="Apply"/>; false if there is no backup.</summary>
    public static bool Restore(IRegistryKey ids)
    {
        if (ids.OpenSubKey(BackupName) is not { } backup) return false;
        foreach (var name in backup.ValueNames)
        {
            var old = backup.GetValue(name);
            if (old is null or Absent) ids.DeleteValue(name);
            else ids.SetValue(name, old);
        }
        ids.DeleteSubKey(BackupName);
        return true;
    }

    /// <summary>One line per value that is not as the bridge needs (for the self-test).</summary>
    public static IReadOnlyList<string> Check(IRegistryKey? ids, int port)
    {
        if (ids is null) return ["IDS Charting's settings are missing"];
        var problems = Wanted(port)
            .Where(w => !Equals(ids.GetValue(w.Key), w.Value))
            .Select(w => $"{w.Key} is \"{ids.GetValue(w.Key) ?? "(not set)"}\", not \"{w.Value}\"")
            .ToList();
        if (ids.GetValue("DDEPostData") is not string post || !post.Contains("<SYMBOL>", StringComparison.OrdinalIgnoreCase))
            problems.Add("DDEPostData has no <SYMBOL>");
        return problems;
    }
}
