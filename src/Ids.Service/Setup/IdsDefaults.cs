namespace Ids.Service.Setup;

/// <summary>
/// The values IDS Charting writes to HKCU\Software\Investment Data Services\Charting Software\Version 2.0 on its
/// first start (captured on the Wine bench). It writes them only when it finds no settings at all, so when setup
/// writes the Price Tails values first, these must be written too, or Price Tails lacks its field names.
/// These are the program's own defaults, not client data.
/// </summary>
public static class IdsDefaults
{
    public static readonly IReadOnlyDictionary<string, object> Values = new Dictionary<string, object>
    {
        ["Chart Height"] = 0x244,
        ["Chart Left"] = 0x0a,
        ["Chart Top"] = 0x0a,
        ["Chart Width"] = 0x30c,
        ["Client Code"] = "",
        ["Clients Initials"] = "",
        ["Colour File"] = "",
        ["DDEAtFieldsEnd"] = "",
        ["DDEAtFieldsStart"] = "/",
        ["DDEBetweenFields"] = ",",
        ["DDEChangeField"] = "DAC",
        ["DDEHighField"] = "HI",
        ["DDELastField"] = "LS",
        ["DDELowField"] = "LO",
        ["DDEOpenField"] = "OPN",
        ["DDEPostData"] = "exchange=yahoo_europe&symbol=<SYMBOL>",
        ["DDEServerHostAddress"] = "212.23.11.107",
        ["DDEServerURL"] = "/cgi-bin/cod3.pl",
        ["DDEService"] = "BDDE",
        ["DDETopic"] = "TKR",
        ["Download Directory"] = @"C:\IDSWin\Download\",
        ["Graph Paper"] = "Yes",
        ["Installed Directory"] = @"C:\IDSWin\",
        ["Last Update OK"] = "Yes",
        ["Last Window"] = "-1",
        ["Old IDS Directory"] = "",
        ["Private Directory"] = @"C:\IDSWin\Private.V20\",
        ["Shared Directory"] = @"C:\IDSWin\Shared\",
        ["Symbols Type"] = "Bridge",
        ["Tapi Device"] = "",
        ["Telephone Number"] = "0161 477 0030",
        ["Use DDE or Internet"] = "DDE",
        ["Version"] = "8.01",
    };

    /// <summary>Writes the defaults that are missing; returns how many it wrote.</summary>
    public static int SeedMissing(IRegistryKey ids)
    {
        int written = 0;
        foreach (var (name, value) in Values)
        {
            if (ids.GetValue(name) is not null) continue;
            ids.SetValue(name, value);
            written++;
        }
        return written;
    }
}
