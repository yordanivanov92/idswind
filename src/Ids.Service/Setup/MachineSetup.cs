using System.Diagnostics;
using System.IO.Compression;
using Ids.Classic.Bde;
using Microsoft.Extensions.Logging;

namespace Ids.Service.Setup;

/// <param name="IdsFolder">C:\IDSWin (the program has the path built in).</param>
/// <param name="BdeFolder">Where BDE is put when it is not installed.</param>
public sealed record MachinePaths(string IdsFolder, string BdeFolder)
{
    public static MachinePaths Default { get; } = new(@"C:\IDSWin",
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Borland", "Common Files", "BDE"));

    public string NetDir => Path.Combine(IdsFolder, "NetDir");
    public string PriceHelper => Path.Combine(IdsFolder, "ReutersPriceServer.exe");
}

public enum MachineNeed { IdsMissing, IdsForeign, OldEngineFiles, NetDirFolder, BdeMissing, NetDirSetting, SharedMemory, PriceHelper }

/// <summary>
/// The machine-wide part of setup (setup spec 6.1), run elevated. It touches only C:\IDSWin, the BDE folder and
/// HKLM (32-bit view, passed in as <c>hklm32</c>): never HKCU or the user's folders, which may belong to the
/// account that answered the admin prompt rather than the signed-in user.
/// </summary>
public static class MachineSetup
{
    public const string EngineKey = @"SOFTWARE\Borland\Database Engine";
    public const string SystemInitKey = @"SOFTWARE\Borland\Database Engine\Settings\SYSTEM\INIT";
    public const string PriceHelperKey = @"SOFTWARE\Classes\CLSID\{040EB72F-A3CA-494E-ACA3-BC17525358A6}\LocalServer32";
    public static readonly string[] OldEngineFiles = ["IDAPI32.DLL", "IDPDX32.DLL", "IDR20009.DLL", "BLW32.DLL"];
    private static readonly string[] NetDirPath = ["DRIVERS", "PARADOX", "INIT", "NET DIR"];
    private static readonly (string Name, string Value)[] SharedMemory = [("SHAREDMEMLOCATION", "5BDE"), ("SHAREDMEMSIZE", "4096")];

    public const string NoIds = "This copy of IDS Setup does not include IDS Charting. Please use the full IDS Setup file.";
    public const string NoBde = "This copy of IDS Setup does not include the database engine. Please use the full IDS Setup file.";
    public const string SetNetDirByHand = "Set NET DIR to C:\\IDSWin\\NetDir in BDE Administrator " +
        "(Configuration → Drivers → Native → PARADOX, then Object → Apply): setup could not read its settings file.";

    public static IReadOnlyList<MachineNeed> Check(MachinePaths p, IRegistryKey hklm32)
    {
        var needs = new List<MachineNeed>();
        switch (IdsFolder.Inspect(p.IdsFolder))
        {
            case IdsFolderState.Absent or IdsFolderState.Empty: needs.Add(MachineNeed.IdsMissing); break;
            case IdsFolderState.Foreign: needs.Add(MachineNeed.IdsForeign); break;
        }
        if (OldEngineFiles.Any(f => File.Exists(Path.Combine(p.IdsFolder, f)))) needs.Add(MachineNeed.OldEngineFiles);
        if (!Directory.Exists(p.NetDir)) needs.Add(MachineNeed.NetDirFolder);
        if (InstalledBde(hklm32) is null) needs.Add(MachineNeed.BdeMissing);
        if (ConfigFile(hklm32) is not { } cfg || !File.Exists(cfg)
            || !string.Equals(BdeConfigFile.Get(File.ReadAllBytes(cfg), NetDirPath), p.NetDir, StringComparison.OrdinalIgnoreCase))
            needs.Add(MachineNeed.NetDirSetting);
        var init = Open(hklm32, SystemInitKey);
        if (SharedMemory.Any(s => !Equals(init?.GetValue(s.Name), s.Value))) needs.Add(MachineNeed.SharedMemory);
        if (!HelperRegistered(p, hklm32)) needs.Add(MachineNeed.PriceHelper);
        return needs;
    }

    /// <summary>Does what <see cref="Check"/> finds missing; returns the problems it could not fix (empty = done).</summary>
    /// <param name="idsZip">The carried IDS folder; null in a build without it.</param>
    /// <param name="registerHelper">Registers ReutersPriceServer.exe (its <c>/regserver</c>).</param>
    /// <param name="grantUsers">Gives Users modify rights on a folder, inherited.</param>
    public static IReadOnlyList<string> Run(MachinePaths p, IRegistryKey hklm32, Func<Stream>? idsZip, BdePayload? bde,
        Action<string> registerHelper, Action<string> grantUsers, ILogger log)
    {
        var needs = Check(p, hklm32);
        if (needs.Contains(MachineNeed.IdsForeign))
            return [$"{p.IdsFolder} holds something other than IDS Charting. Move it away first, then run setup again."];
        var problems = new List<string>();

        if (needs.Contains(MachineNeed.IdsMissing))
        {
            if (idsZip is null) return [NoIds];
            using (var zip = idsZip()) IdsFolder.Unpack(zip, p.IdsFolder);
            log.LogInformation("Setup: IDS Charting unpacked to {Folder}", p.IdsFolder);
        }

        var aside = Path.Combine(p.IdsFolder, "_old_bde");
        foreach (var f in OldEngineFiles.Where(f => File.Exists(Path.Combine(p.IdsFolder, f))))
        {
            Directory.CreateDirectory(aside);
            File.Move(Path.Combine(p.IdsFolder, f), Path.Combine(aside, f), overwrite: true);
            log.LogInformation("Setup: moved the old engine file {File} to {Folder}", f, aside);
        }
        Directory.CreateDirectory(p.NetDir);
        grantUsers(p.IdsFolder);

        if (InstalledBde(hklm32) is null)
        {
            if (bde is null) problems.Add(NoBde);
            else
            {
                InstallBde(p, hklm32, bde);
                log.LogInformation("Setup: database engine installed in {Folder}", p.BdeFolder);
            }
        }

        if (ConfigFile(hklm32) is { } cfg)
        {
            var bytes = File.Exists(cfg) ? File.ReadAllBytes(cfg) : BdeConfigFile.Default();
            if (BdeConfigFile.Set(bytes, p.NetDir, NetDirPath) is { } changed)
            {
                if (!File.Exists(cfg) || !changed.AsSpan().SequenceEqual(bytes)) File.WriteAllBytes(cfg, changed);
                log.LogInformation("Setup: NET DIR is {NetDir} in {Cfg}", p.NetDir, cfg);
            }
            else problems.Add(SetNetDirByHand);
        }
        else if (InstalledBde(hklm32) is not null) problems.Add(SetNetDirByHand);   // BDE there, but no config file named

        var init = Open(hklm32, SystemInitKey, create: true)!;
        foreach (var (name, value) in SharedMemory) init.SetValue(name, value);

        if (!HelperRegistered(p, hklm32) && File.Exists(p.PriceHelper))
        {
            registerHelper(p.PriceHelper);
            log.LogInformation("Setup: registered {Exe}", p.PriceHelper);
        }
        if (!HelperRegistered(p, hklm32))
            problems.Add("The live-price helper (ReutersPriceServer.exe) could not be registered: daily prices still work, but not today's bar.");
        return problems;
    }

    public static bool IdsRunning() => Process.GetProcessesByName("IdsWinV2").Length > 0;

    /// <summary>A registry key by a backslash path (missing keys created when <paramref name="create"/>).</summary>
    public static IRegistryKey? Open(IRegistryKey root, string path, bool create = false)
    {
        var key = root;
        foreach (var part in path.Split('\\', StringSplitOptions.RemoveEmptyEntries))
        {
            var next = key.OpenSubKey(part) ?? (create ? key.CreateSubKey(part) : null);
            if (next is null) return null;
            key = next;
        }
        return key;
    }

    /// <summary>The installed BDE's folder (first DLLPATH entry holding IDAPI32.DLL), or null.</summary>
    private static string? InstalledBde(IRegistryKey hklm32) =>
        Open(hklm32, EngineKey)?.GetValue("DLLPATH") is string dllPath
        && dllPath.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() is { } first
        && File.Exists(Path.Combine(first, "IDAPI32.DLL"))
            ? first : null;

    private static string? ConfigFile(IRegistryKey hklm32) => Open(hklm32, EngineKey)?.GetValue("CONFIGFILE01") as string;

    private static bool HelperRegistered(MachinePaths p, IRegistryKey hklm32) =>
        Open(hklm32, PriceHelperKey)?.GetValue("") is string server
        && server.Trim().Trim('"').StartsWith(p.PriceHelper, StringComparison.OrdinalIgnoreCase);

    private static void InstallBde(MachinePaths p, IRegistryKey hklm32, BdePayload bde)
    {
        Directory.CreateDirectory(p.BdeFolder);
        using (var zip = new ZipArchive(bde.Files(), ZipArchiveMode.Read))
            zip.ExtractToDirectory(p.BdeFolder, overwriteFiles: true);
        foreach (var v in bde.Registry)
        {
            var key = Open(hklm32, @"SOFTWARE\Borland\" + v.Key, create: true)!;
            var value = v.Value.Replace(@"{BDE}\", p.BdeFolder + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                .Replace("{BDE}", p.BdeFolder, StringComparison.Ordinal);
            key.SetValue(v.Name, v.Kind == "dword" ? int.Parse(value, System.Globalization.CultureInfo.InvariantCulture) : value);
        }
    }
}
