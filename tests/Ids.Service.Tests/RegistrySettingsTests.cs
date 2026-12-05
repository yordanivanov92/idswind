using Ids.Service.Setup;
namespace Ids.Service.Tests;

/// <summary>An in-memory registry key.</summary>
public sealed class MemoryKey : IRegistryKey
{
    public Dictionary<string, object> Values { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, MemoryKey> Subkeys { get; } = new(StringComparer.OrdinalIgnoreCase);

    public object? GetValue(string name) => Values.GetValueOrDefault(name);
    public void SetValue(string name, object value) => Values[name] = value;
    public void DeleteValue(string name) => Values.Remove(name);
    public IReadOnlyList<string> ValueNames => Values.Keys.ToList();
    public IRegistryKey? OpenSubKey(string name) => Subkeys.GetValueOrDefault(name);
    public IRegistryKey CreateSubKey(string name) => Subkeys.TryGetValue(name, out var k) ? k : Subkeys[name] = new MemoryKey();
    public void DeleteSubKey(string name) => Subkeys.Remove(name);
}

public class PriceTailsSettingsTests
{
    /// <summary>The client's values on the XP machine (docs/spikes/S3-price-tails.md).</summary>
    private static MemoryKey Client() => new()
    {
        Values =
        {
            ["Use DDE or Internet"] = "DDE",
            ["DDEServerHostAddress"] = "212.23.11.107",
            ["DDEServerURL"] = "/cgi-bin/cod3.pl",
            ["DDEPostData"] = "exchange=yahoo_europe&symbol=<SYMBOL>",
            ["Symbols Type"] = "Bridge",
            ["DCOM Server Machine"] = "",
            ["Price Tails"] = 1,
            ["DDEService"] = "BDDE",
        },
    };

    [Fact]
    public void Apply_sets_the_S3_values()
    {
        var key = Client();
        PriceTailsSettings.Apply(key, 18731);
        Assert.Equal("Internet", key.Values["Use DDE or Internet"]);
        Assert.Equal("127.0.0.1", key.Values["DDEServerHostAddress"]);
        Assert.Equal(":18731/cgi-bin/cod3.pl", key.Values["DDEServerURL"]);
        Assert.Equal("Reuters", key.Values["Symbols Type"]);
        Assert.Equal("", key.Values["DCOM Server Machine"]);
        Assert.Equal(1, key.Values["Price Tails"]);
        Assert.Equal("exchange=yahoo_europe&symbol=<SYMBOL>", key.Values["DDEPostData"]);
        Assert.Equal("BDDE", key.Values["DDEService"]);
        Assert.Empty(PriceTailsSettings.Check(key, 18731));
    }

    [Fact]
    public void Restore_puts_back_the_old_values_and_removes_the_backup()
    {
        var key = Client();
        var before = new Dictionary<string, object>(key.Values);
        PriceTailsSettings.Apply(key, 18731);
        Assert.True(PriceTailsSettings.Restore(key));
        Assert.Equal(before, key.Values);
        Assert.Empty(key.Subkeys);
    }

    [Fact]
    public void Applying_again_keeps_the_first_backup()
    {
        var key = Client();
        PriceTailsSettings.Apply(key, 18731);
        PriceTailsSettings.Apply(key, 18800);   // a reinstall with another port
        Assert.Equal(":18800/cgi-bin/cod3.pl", key.Values["DDEServerURL"]);
        PriceTailsSettings.Restore(key);
        Assert.Equal("212.23.11.107", key.Values["DDEServerHostAddress"]);
        Assert.Equal("/cgi-bin/cod3.pl", key.Values["DDEServerURL"]);
    }

    [Fact]
    public void Values_the_PC_never_had_are_removed_again()
    {
        var key = new MemoryKey();   // IDS Charting never run on this PC
        PriceTailsSettings.Apply(key, 18731);
        Assert.Equal("exchange=yahoo_europe&symbol=<SYMBOL>", key.Values["DDEPostData"]);
        PriceTailsSettings.Restore(key);
        Assert.Equal(new Dictionary<string, object> { ["Price Tails"] = 1 }, key.Values);   // charts need it in every case
    }

    [Fact]
    public void Post_data_without_the_symbol_placeholder_is_replaced()
    {
        var key = Client();
        key.Values["DDEPostData"] = "";
        PriceTailsSettings.Apply(key, 18731);
        Assert.Equal("exchange=yahoo_europe&symbol=<SYMBOL>", key.Values["DDEPostData"]);
    }

    [Fact]
    public void Restore_without_a_backup_changes_nothing()
    {
        var key = Client();
        Assert.False(PriceTailsSettings.Restore(key));
        Assert.Equal("DDE", key.Values["Use DDE or Internet"]);
    }

    [Fact]
    public void Check_names_each_value_that_differs()
    {
        var problems = PriceTailsSettings.Check(Client(), 18731);
        Assert.Contains(problems, p => p.Contains("Use DDE or Internet") && p.Contains("DDE") && p.Contains("Internet"));
        Assert.Contains(problems, p => p.Contains("DDEServerURL"));
        Assert.DoesNotContain(problems, p => p.Contains("Price Tails"));
    }
}

public class IdsDefaultsTests
{
    [Fact]
    public void Seeding_a_new_profile_writes_all_defaults()
    {
        var key = new MemoryKey();
        Assert.Equal(33, IdsDefaults.SeedMissing(key));
        Assert.Equal("HI", key.Values["DDEHighField"]);
        Assert.Equal(",", key.Values["DDEBetweenFields"]);
        Assert.Equal(0x244, key.Values["Chart Height"]);
        Assert.Equal(@"C:\IDSWin\Shared\", key.Values["Shared Directory"]);
    }

    [Fact]
    public void Seeding_keeps_existing_values()
    {
        var key = new MemoryKey { Values = { ["DDEServerHostAddress"] = "127.0.0.1" } };
        Assert.Equal(32, IdsDefaults.SeedMissing(key));
        Assert.Equal("127.0.0.1", key.Values["DDEServerHostAddress"]);
    }

    [Fact]
    public void Seed_then_apply_gives_the_bridge_values_and_a_backup_of_the_ids_defaults()
    {
        var key = new MemoryKey();
        IdsDefaults.SeedMissing(key);
        PriceTailsSettings.Apply(key, 18731);
        Assert.Equal("127.0.0.1", key.Values["DDEServerHostAddress"]);
        Assert.Equal("212.23.11.107", key.Subkeys[PriceTailsSettings.BackupName].Values["DDEServerHostAddress"]);
        Assert.Equal("LO", key.Values["DDELowField"]);
    }

    [Fact]
    public void Price_tails_is_left_at_1_on_restore()
    {
        var key = new MemoryKey();
        IdsDefaults.SeedMissing(key);
        PriceTailsSettings.Apply(key, 18731);
        Assert.False(key.Subkeys[PriceTailsSettings.BackupName].Values.ContainsKey("Price Tails"));
        PriceTailsSettings.Restore(key);
        Assert.Equal(1, key.Values["Price Tails"]);
        Assert.Equal("DDE", key.Values["Use DDE or Internet"]);
    }
}

public class AutostartTests
{
    [Fact]
    public void Enable_writes_the_quoted_path_and_disable_removes_it()
    {
        var run = new MemoryKey();
        const string exe = @"C:\Program Files (x86)\IDS Price Service\IdsPriceService.exe";
        Autostart.Enable(run, exe);
        Assert.Equal($"\"{exe}\"", run.Values[Autostart.Name]);
        Assert.True(Autostart.IsEnabled(run, exe));
        Autostart.Disable(run);
        Assert.False(Autostart.IsEnabled(run, exe));
        Autostart.Disable(run);   // twice is fine
    }
}
