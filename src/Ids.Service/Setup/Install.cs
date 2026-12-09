namespace Ids.Service.Setup;

/// <summary>Where the program is installed for the user: %LOCALAPPDATA%\Programs\IDS Price Service.</summary>
public sealed record InstallPaths(string ProgramFolder)
{
    public static InstallPaths Default { get; } = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "IDS Price Service"));

    public string Exe => Path.Combine(ProgramFolder, "IdsPriceService.exe");
    public string Manual => Path.Combine(ProgramFolder, "manual.html");
    public string Mapping => Path.Combine(ProgramFolder, "mapping.csv");
}

/// <summary>What a start of the program is for (setup spec 6.5).</summary>
public enum LaunchMode { Tray, Setup, Repair, NewerInstalled, MachineSetup, Uninstall, LegacyInstall, Charts }

public static class Install
{
    public const string UninstallName = "IDS Price Service";
    public const string UninstallRootPath = @"Software\Microsoft\Windows\CurrentVersion\Uninstall";

    public static LaunchMode Decide(string[] args, string processPath, string installedExe, Version thisVersion, Version? installedVersion)
    {
        switch (args.FirstOrDefault()?.ToLowerInvariant())
        {
            case "--setup-machine": return LaunchMode.MachineSetup;
            case "--uninstall": return LaunchMode.Uninstall;
            case "--install": return LaunchMode.LegacyInstall;
            case "--charts": return LaunchMode.Charts;
        }
        if (string.Equals(processPath, installedExe, StringComparison.OrdinalIgnoreCase)) return LaunchMode.Tray;
        if (installedVersion is null || thisVersion > installedVersion) return LaunchMode.Setup;
        return thisVersion == installedVersion ? LaunchMode.Repair : LaunchMode.NewerInstalled;
    }

    /// <summary>The entry in Settings → Apps (HKCU, per user). <paramref name="uninstallRoot"/> is
    /// HKCU\Software\Microsoft\Windows\CurrentVersion\Uninstall.</summary>
    public static void WriteUninstallEntry(IRegistryKey uninstallRoot, InstallPaths p, Version v, long sizeKb)
    {
        var e = uninstallRoot.CreateSubKey(UninstallName);
        e.SetValue("DisplayName", "IDS Price Service");
        e.SetValue("DisplayVersion", v.ToString(3));
        e.SetValue("DisplayIcon", $"\"{p.Exe}\"");
        e.SetValue("InstallLocation", p.ProgramFolder);
        e.SetValue("UninstallString", $"\"{p.Exe}\" --uninstall");
        e.SetValue("EstimatedSize", checked((int)sizeKb));
        e.SetValue("NoModify", 1);
        e.SetValue("NoRepair", 1);
    }

    public static void RemoveUninstallEntry(IRegistryKey uninstallRoot) => uninstallRoot.DeleteSubKey(UninstallName);
}
