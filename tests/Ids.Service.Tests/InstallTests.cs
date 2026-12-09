using Ids.Service.Setup;

namespace Ids.Service.Tests;

public class InstallTests
{
    private static readonly InstallPaths Paths = new(@"C:\Users\u\AppData\Local\Programs\IDS Price Service");
    private const string Downloads = @"C:\Users\u\Downloads\IDS Setup.exe";
    private static readonly Version V1 = new(1, 0, 26339), V2 = new(1, 0, 26340);

    private static LaunchMode Decide(string path, Version? installed, params string[] args) =>
        Install.Decide(args, path, Paths.Exe, V2, installed);

    [Fact] public void Installed_copy_runs_as_tray() => Assert.Equal(LaunchMode.Tray, Decide(Paths.Exe.ToUpperInvariant(), V2));
    [Fact] public void Nothing_installed_gives_setup() => Assert.Equal(LaunchMode.Setup, Decide(Downloads, null));
    [Fact] public void Newer_file_gives_setup() => Assert.Equal(LaunchMode.Setup, Decide(Downloads, V1));
    [Fact] public void Same_version_gives_repair() => Assert.Equal(LaunchMode.Repair, Decide(Downloads, V2));

    [Fact]
    public void Older_file_never_downgrades() =>
        Assert.Equal(LaunchMode.NewerInstalled, Install.Decide([], Downloads, Paths.Exe, V1, V2));

    [Fact] public void Machine_part_argument() => Assert.Equal(LaunchMode.MachineSetup, Decide(Downloads, null, "--setup-machine", @"C:\log.txt"));
    [Fact] public void Uninstall_argument() => Assert.Equal(LaunchMode.Uninstall, Decide(Paths.Exe, V2, "--uninstall"));
    [Fact] public void Charts_argument_opens_the_charts() => Assert.Equal(LaunchMode.Charts, Decide(Paths.Exe, V2, "--charts"));
    [Fact] public void Legacy_install_argument() => Assert.Equal(LaunchMode.LegacyInstall, Decide(Downloads, null, "--install"));

    [Fact]
    public void Uninstall_entry_has_the_values()
    {
        var root = new MemoryKey();
        Install.WriteUninstallEntry(root, Paths, V2, 52_000);
        var e = root.Subkeys[Install.UninstallName];
        Assert.Equal("IDS Price Service", e.Values["DisplayName"]);
        Assert.Equal("1.0.26340", e.Values["DisplayVersion"]);
        Assert.Equal($"\"{Paths.Exe}\" --uninstall", e.Values["UninstallString"]);
        Assert.Equal($"\"{Paths.Exe}\"", e.Values["DisplayIcon"]);
        Assert.Equal(Paths.ProgramFolder, e.Values["InstallLocation"]);
        Assert.Equal(52_000, e.Values["EstimatedSize"]);
        Assert.Equal(1, e.Values["NoModify"]);
        Assert.Equal(1, e.Values["NoRepair"]);

        Install.RemoveUninstallEntry(root);
        Assert.Empty(root.Subkeys);
    }
}
