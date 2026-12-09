using Markdig;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using Ids.Service;
using Ids.Service.Setup;
using Microsoft.Extensions.Logging;

namespace IdsPriceService;

/// <summary>The user part of setup on Windows (setup spec 6.2), and uninstall (6.3).</summary>
internal sealed class UserSetup(ILogger log) : IInstallSteps
{
    public const string MappingResource = "mapping.csv";
    public const string ManualResource = "MANUAL.md";
    private const string IdsShortcut = "IDS Charting.lnk";
    private const string ServiceShortcut = "IDS Price Service.lnk";
    private const string ChartsShortcut = "IDS Charts.lnk";

    public void StopRunningApp() => AppSignal.StopAndWait(TimeSpan.FromSeconds(60));

    public void CopyProgram(string sourceExe, InstallPaths p)
    {
        Directory.CreateDirectory(p.ProgramFolder);
        if (!string.Equals(Path.GetFullPath(sourceExe), Path.GetFullPath(p.Exe), StringComparison.OrdinalIgnoreCase))
            SetupReport.ReplaceFile(sourceExe, p.Exe);   // through a .new copy: never a half-copied program
        DeleteFileW(p.Exe + ":Zone.Identifier");   // the "downloaded from the internet" mark: no warning at every start
    }

    public void WriteFiles(InstallPaths p)
    {
        using (var mapping = Resource(MappingResource))
        using (var file = File.Create(p.Mapping)) mapping.CopyTo(file);
        File.WriteAllText(p.Manual, ManualHtml());
    }

    public void WriteSettings(InstallPaths p, ServiceSettings s)
    {
        using (var ids = WindowsRegistryKey.CurrentUser(PriceTailsSettings.KeyPath))
        {
            int seeded = IdsDefaults.SeedMissing(ids);
            if (seeded > 0) log.LogInformation("Setup: wrote {Count} of IDS Charting's own default settings", seeded);
            PriceTailsSettings.Apply(ids, s.Port);
        }
        using var run = WindowsRegistryKey.CurrentUser(Autostart.RunKeyPath);
        Autostart.Enable(run, p.Exe);
    }

    public void CreateShortcuts(InstallPaths p)
    {
        var ids = MachinePaths.Default.IdsFolder;
        var programs = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
        Shortcut(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), IdsShortcut), Path.Combine(ids, "IdsWinV2.exe"), ids);
        Shortcut(Path.Combine(programs, IdsShortcut), Path.Combine(ids, "IdsWinV2.exe"), ids);
        Shortcut(Path.Combine(programs, ServiceShortcut), p.Exe, p.ProgramFolder);
        Shortcut(Path.Combine(programs, ChartsShortcut), p.Exe, p.ProgramFolder, "--charts");
    }

    public void WriteUninstallEntry(InstallPaths p)
    {
        long kb = Directory.EnumerateFiles(p.ProgramFolder).Sum(f => new FileInfo(f).Length) / 1024;
        using var root = WindowsRegistryKey.CurrentUser(Install.UninstallRootPath);
        Install.WriteUninstallEntry(root, p, Program.Version, kb);
    }

    public void StartApp(InstallPaths p) =>
        Process.Start(new ProcessStartInfo(p.Exe) { UseShellExecute = true, WorkingDirectory = p.ProgramFolder });

    /// <summary>Settings → Apps → Uninstall. Leaves IDS Charting, BDE and the IDS Charting shortcuts.</summary>
    public int Uninstall(InstallPaths p)
    {
        try
        {
            StopRunningApp();
            if (Setup.Uninstall(log) != 0) throw new InvalidOperationException("putting IDS Charting's old settings back failed");
            File.Delete(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), ServiceShortcut));
            File.Delete(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), ChartsShortcut));
            using (var root = WindowsRegistryKey.CurrentUser(Install.UninstallRootPath)) Install.RemoveUninstallEntry(root);
            var data = ServicePaths.Default.Root;
            var answer = MessageBox.Show(
                $"IDS Price Service is being removed. IDS Charting stays, with the prices already written.\n\n" +
                $"Also delete the downloaded prices, logs and backups?\n({data})",
                "IDS Price Service", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
            if (answer == DialogResult.Yes)
            {
                Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
                try { Directory.Delete(data, true); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    log.LogWarning("Uninstall: could not delete all of {Folder} ({Reason})", data, e.Message);
                }
            }
            // This program cannot delete its own folder while it runs: a hidden command does it a few seconds later.
            Process.Start(new ProcessStartInfo("cmd.exe", $"/c ping -n 4 127.0.0.1 >nul & rmdir /s /q \"{p.ProgramFolder}\"")
            {
                CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = Path.GetTempPath(),
            });
            return 0;
        }
        catch (Exception e)
        {
            log.LogError(e, "Uninstall failed");
            MessageBox.Show($"Removing IDS Price Service did not finish:\n\n{e.Message}", "IDS Price Service",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
    }

    public static Stream Resource(string name) =>
        Assembly.GetExecutingAssembly().GetManifestResourceStream(name) ?? throw new FileNotFoundException($"{name} is not in this copy of the program");

    /// <summary>The manual as a web page (from the embedded MANUAL.md).</summary>
    public static string ManualHtml()
    {
        using var reader = new StreamReader(Resource(ManualResource));
        var body = Markdig.Markdown.ToHtml(reader.ReadToEnd(), new Markdig.MarkdownPipelineBuilder().UseAdvancedExtensions().Build());
        return "<!DOCTYPE html><html><head><meta charset=\"utf-8\"><title>IDS Charting and IDS Price Service: manual</title>" +
            "<style>body{font-family:Segoe UI,Arial,sans-serif;max-width:52em;margin:2em auto;padding:0 1em;line-height:1.5}" +
            "table{border-collapse:collapse}td,th{border:1px solid #ccc;padding:.3em .6em;vertical-align:top}" +
            "code{background:#f3f3f3;padding:0 .2em}</style></head><body>" + body + "</body></html>";
    }

    private static void Shortcut(string lnk, string target, string workingFolder, string arguments = "")
    {
        Directory.CreateDirectory(Path.GetDirectoryName(lnk)!);
        var shellType = Type.GetTypeFromProgID("WScript.Shell") ?? throw new InvalidOperationException("WScript.Shell is not available");
        dynamic shell = Activator.CreateInstance(shellType)!;
        try
        {
            dynamic s = shell.CreateShortcut(lnk);
            s.TargetPath = target;
            s.WorkingDirectory = workingFolder;
            s.Arguments = arguments;
            s.Save();
            Marshal.FinalReleaseComObject(s);
        }
        finally { Marshal.FinalReleaseComObject(shell); }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern bool DeleteFileW(string path);
}
