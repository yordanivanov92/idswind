using System.Diagnostics;
using Ids.Service;
using Ids.Service.Setup;
using Microsoft.Extensions.Logging;

namespace IdsPriceService;

internal static class Program
{
    /// <summary>This program's version (set by the build: tools/build-setup.sh passes SetupVersion).</summary>
    public static Version Version { get; } = typeof(Program).Assembly.GetName().Version ?? new Version(1, 0, 0);

    /// <summary>The version of the installed copy, or null when there is none.</summary>
    private static Version? InstalledVersion(InstallPaths p) =>
        File.Exists(p.Exe) && Version.TryParse(FileVersionInfo.GetVersionInfo(p.Exe).FileVersion, out var v) ? v : null;

    /// <summary>The "IDS Charts" shortcut: starts IDS Price Service if it is not running, then opens this Windows
    /// user's charts (the port and id its tray app recorded in charts.json; another user's may answer on 18732).</summary>
    private static int OpenCharts(InstallPaths installed, ServicePaths paths, ILogger log)
    {
        var record = ChartsInstance.PathIn(paths);
        if (!AppSignal.IsRunning())
        {
            var exe = File.Exists(installed.Exe) ? installed.Exe : Environment.ProcessPath!;
            Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe)! });
        }
        // the file is read again each time: a tray app that is just starting writes it once it has its port
        ChartsInstance? mine = null;
        for (int i = 0; i < 40 && (mine = Mine(ChartsInstance.Load(record))) is null; i++) Thread.Sleep(500);
        if (mine is null)
        {
            log.LogWarning("IDS Charts did not answer (record {Record}: {Instance})", record, ChartsInstance.Load(record));
            MessageBox.Show($"IDS Charts did not start. The log is in {paths.Logs}.", "IDS Charts",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return 1;
        }
        Process.Start(new ProcessStartInfo($"http://127.0.0.1:{mine.Port}/") { UseShellExecute = true });
        return 0;
    }

    /// <summary>The instance when the charts on its port are this user's (they answer with its id).</summary>
    private static ChartsInstance? Mine(ChartsInstance? recorded)
    {
        if (recorded is null) return null;
        try
        {
            using var http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(2) };
            var json = http.GetStringAsync($"http://127.0.0.1:{recorded.Port}/api/instance").GetAwaiter().GetResult();
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            return doc.RootElement.GetProperty("id").GetString() == recorded.Id ? recorded : null;
        }
        catch (Exception e) when (e is System.Net.Http.HttpRequestException or TaskCanceledException
            or System.Text.Json.JsonException or KeyNotFoundException or InvalidOperationException) { return null; }
    }

    /// <summary>
    /// One file for everything (setup spec 6.5):
    /// <list type="bullet">
    /// <item>run from the installed folder with no arguments: the tray app (one per user);</item>
    /// <item>run from anywhere else: the setup window (install, repair, or "a newer version is installed");</item>
    /// <item><c>--setup-machine &lt;logs&gt;</c>: the elevated machine part of setup;</item>
    /// <item><c>--uninstall</c>: Settings → Apps → Uninstall;</item>
    /// <item><c>--charts</c>: the IDS Charts shortcut (starts the tray app if needed, then opens the browser);</item>
    /// <item><c>--install</c>: only the Price Tails settings and autostart (used by the bench scripts).</item>
    /// </list>
    /// </summary>
    [STAThread]
    private static int Main(string[] args)
    {
        var paths = ServicePaths.Default;
        Directory.CreateDirectory(paths.Root);
        var settings = ServiceSettings.Load(paths.Settings);
        using var logs = new FileLoggerProvider(paths.Logs, TimeProvider.System);
        var log = logs.CreateLogger("service");

        var installed = InstallPaths.Default;
        var mode = Install.Decide(args, Environment.ProcessPath!, installed.Exe, Version, InstalledVersion(installed));
        switch (mode)
        {
            case LaunchMode.LegacyInstall:
                return Setup.Install(settings, Environment.ProcessPath!, log);
            case LaunchMode.Charts:
                return OpenCharts(installed, paths, log);
            case LaunchMode.MachineSetup:
                return Elevation.MachinePart(args.ElementAtOrDefault(1) ?? paths.Logs);
            case LaunchMode.Uninstall:
                Application.EnableVisualStyles();
                return new UserSetup(log).Uninstall(installed);
            case LaunchMode.Setup or LaunchMode.Repair or LaunchMode.NewerInstalled:
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.SetHighDpiMode(HighDpiMode.SystemAware);
                log.LogInformation("IDS Setup {Version} started ({Mode})", Version.ToString(3), mode);
                Application.Run(new SetupWindow(mode, paths, settings, log, InstalledVersion(installed)));
                return 0;
        }

        // The tray app. Its price list is written by setup; a copy started elsewhere writes its own.
        if (settings.MappingFile is null && !File.Exists(settings.Mapping))
        {
            using var mapping = UserSetup.Resource(UserSetup.MappingResource);
            using var file = File.Create(settings.Mapping);
            mapping.CopyTo(file);
        }

        using var single = new Mutex(true, AppSignal.RunningMutex, out var first);
        if (!first) return 0;   // already running: its icon is by the clock

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.SetHighDpiMode(HighDpiMode.SystemAware);
        // An error in a menu or timer handler is logged and the app carries on (no .NET error dialog).
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => log.LogError(e.Exception, "Unexpected error");
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            log.LogError(e.ExceptionObject as Exception, "Unexpected error; IDS Price Service stops");

        TrayApp app;
        try
        {
            app = new TrayApp(paths, settings, logs, log);
        }
        catch (Exception e)
        {
            log.LogError(e, "IDS Price Service could not start");
            MessageBox.Show($"IDS Price Service could not start:\n\n{e.Message}\n\nThe log is in {paths.Logs}",
                "IDS Price Service", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
        using (app) Application.Run(app);
        return 0;
    }
}
