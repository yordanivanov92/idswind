using System.IO.Compression;
using Ids.Classic.Bde;
using Ids.Service.Setup;
using Microsoft.Extensions.Logging.Abstractions;

namespace Ids.Service.Tests;

public sealed class MachineSetupTests : IDisposable
{
    private readonly TempDir _temp = new();
    private readonly MemoryKey _hklm = new();
    private readonly List<string> _granted = new();
    private readonly MachinePaths _paths;
    private static readonly string[] NetDir = ["DRIVERS", "PARADOX", "INIT", "NET DIR"];

    public MachineSetupTests() =>
        _paths = new MachinePaths(Path.Combine(_temp.Path, "IDSWin"), Path.Combine(_temp.Path, "Borland", "BDE"));

    public void Dispose() => _temp.Dispose();

    private static Func<Stream> IdsZip() => () =>
    {
        var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var name in new[] { "IdsWinV2.exe", "ReutersPriceServer.exe", "IDAPI32.DLL", "Shared/a.DB", "Private.V20/b.DB" })
                using (var w = new StreamWriter(zip.CreateEntry(name).Open())) w.Write(name);
        ms.Position = 0;
        return ms;
    };

    private static BdePayload Bde() => new(() =>
    {
        var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            using (var w = new StreamWriter(zip.CreateEntry("IDAPI32.DLL").Open())) w.Write("bde");
            using var cfg = zip.CreateEntry("IDAPI32.CFG").Open();
            cfg.Write(BdeConfigFileTests.BdeDefault());
        }
        ms.Position = 0;
        return ms;
    },
    [
        new(@"Database Engine", "CONFIGFILE01", "sz", @"{BDE}\IDAPI32.CFG"),
        new(@"Database Engine", "DLLPATH", "sz", @"{BDE};C:\IDSWin"),
        new(@"Database Engine\Settings\SYSTEM\INIT", "LANGDRIVER", "sz", "DBWINUS0"),
        new(@"BLW32", "BLAPIPATH", "sz", "{BDE}"),
    ]);

    /// <summary>Stands in for ReutersPriceServer.exe /regserver.</summary>
    private void Register(string exe) =>
        MachineSetup.Open(_hklm, MachineSetup.PriceHelperKey, create: true)!.SetValue("", exe);

    private IReadOnlyList<string> Run(Func<Stream>? ids = null, BdePayload? bde = null) =>
        MachineSetup.Run(_paths, _hklm, ids ?? IdsZip(), bde ?? Bde(), Register, _granted.Add, NullLogger.Instance);

    [Fact]
    public void Fresh_pc_needs_everything() =>
        Assert.Equal(
            [MachineNeed.IdsMissing, MachineNeed.NetDirFolder, MachineNeed.BdeMissing, MachineNeed.NetDirSetting,
             MachineNeed.SharedMemory, MachineNeed.PriceHelper],
            MachineSetup.Check(_paths, _hklm));

    [Fact]
    public void Run_on_a_fresh_pc_leaves_nothing_needed()
    {
        Assert.Empty(Run());
        Assert.Empty(MachineSetup.Check(_paths, _hklm));
        var cfg = File.ReadAllBytes(Path.Combine(_paths.BdeFolder, "IDAPI32.CFG"));
        Assert.Equal(_paths.NetDir, BdeConfigFile.Get(cfg, NetDir));
        var engine = MachineSetup.Open(_hklm, MachineSetup.EngineKey)!;
        Assert.Equal(Path.Combine(_paths.BdeFolder, "IDAPI32.CFG"), engine.GetValue("CONFIGFILE01"));
        Assert.Equal(_paths.BdeFolder + @";C:\IDSWin", engine.GetValue("DLLPATH"));
        Assert.Equal("5BDE", MachineSetup.Open(_hklm, MachineSetup.SystemInitKey)!.GetValue("SHAREDMEMLOCATION"));
        Assert.Equal([_paths.IdsFolder], _granted);
        Assert.True(Directory.Exists(_paths.NetDir));
    }

    [Fact]
    public void Existing_bde_keeps_its_files_and_gets_net_dir_set()
    {
        Directory.CreateDirectory(_paths.BdeFolder);
        File.WriteAllText(Path.Combine(_paths.BdeFolder, "IDAPI32.DLL"), "theirs");
        File.WriteAllText(Path.Combine(_paths.BdeFolder, "marker.txt"), "keep");
        var cfgPath = Path.Combine(_paths.BdeFolder, "IDAPI32.CFG");
        File.WriteAllBytes(cfgPath, BdeConfigFileTests.BdeDefault());
        var engine = MachineSetup.Open(_hklm, MachineSetup.EngineKey, create: true)!;
        engine.SetValue("DLLPATH", _paths.BdeFolder);
        engine.SetValue("CONFIGFILE01", cfgPath);

        Assert.DoesNotContain(MachineNeed.BdeMissing, MachineSetup.Check(_paths, _hklm));
        Assert.Empty(Run());
        Assert.Equal("theirs", File.ReadAllText(Path.Combine(_paths.BdeFolder, "IDAPI32.DLL")));
        Assert.True(File.Exists(Path.Combine(_paths.BdeFolder, "marker.txt")));
        Assert.Equal(_paths.NetDir, BdeConfigFile.Get(File.ReadAllBytes(cfgPath), NetDir));
    }

    [Fact]
    public void Old_engine_files_are_moved_aside()
    {
        Assert.Empty(Run());   // the carried folder holds IDAPI32.DLL, as the client's does
        Assert.False(File.Exists(Path.Combine(_paths.IdsFolder, "IDAPI32.DLL")));
        Assert.True(File.Exists(Path.Combine(_paths.IdsFolder, "_old_bde", "IDAPI32.DLL")));
    }

    [Fact]
    public void Foreign_ids_folder_stops_before_any_change()
    {
        Directory.CreateDirectory(Path.Combine(_paths.IdsFolder, "Shared"));
        var problems = Run();
        Assert.Single(problems);
        Assert.Contains("something other than IDS Charting", problems[0]);
        Assert.False(Directory.Exists(_paths.BdeFolder));
        Assert.Null(MachineSetup.Open(_hklm, MachineSetup.EngineKey));
        Assert.Empty(_granted);
    }

    [Fact]
    public void Unreadable_cfg_gives_the_bde_administrator_instruction()
    {
        Directory.CreateDirectory(_paths.BdeFolder);
        File.WriteAllText(Path.Combine(_paths.BdeFolder, "IDAPI32.DLL"), "theirs");
        var cfgPath = Path.Combine(_paths.BdeFolder, "IDAPI32.CFG");
        File.WriteAllBytes(cfgPath, [9, 9, 9]);
        var engine = MachineSetup.Open(_hklm, MachineSetup.EngineKey, create: true)!;
        engine.SetValue("DLLPATH", _paths.BdeFolder);
        engine.SetValue("CONFIGFILE01", cfgPath);

        var problems = Run();
        Assert.Contains(problems, p => p.Contains("BDE Administrator") && p.Contains("NET DIR"));
        Assert.Equal([9, 9, 9], File.ReadAllBytes(cfgPath));
    }

    [Fact]
    public void Installed_bde_without_a_config_file_entry_gives_the_bde_administrator_instruction()
    {
        Directory.CreateDirectory(_paths.BdeFolder);
        File.WriteAllText(Path.Combine(_paths.BdeFolder, "IDAPI32.DLL"), "theirs");
        MachineSetup.Open(_hklm, MachineSetup.EngineKey, create: true)!.SetValue("DLLPATH", _paths.BdeFolder);
        var problems = MachineSetup.Run(_paths, _hklm, IdsZip(), null, Register, _granted.Add, NullLogger.Instance);
        Assert.Contains(MachineSetup.SetNetDirByHand, problems);
    }

    [Fact]
    public void A_copy_without_ids_says_so()
    {
        var problems = MachineSetup.Run(_paths, _hklm, null, Bde(), Register, _granted.Add, NullLogger.Instance);
        Assert.Contains(problems, p => p.Contains("does not include IDS Charting"));
    }

    [Fact]
    public void Ids_running_is_false_in_tests() => Assert.False(MachineSetup.IdsRunning());
}
