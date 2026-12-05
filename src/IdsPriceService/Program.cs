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

    /// <summary>
    /// One file for everything (setup spec 6.5):
    /// <list type="bullet">
    /// <item>run from the installed folder with no arguments: the tray app (one per user);</item>
    /// <item>run from anywhere else: the setup window (install, repair, or "a newer version is installed");</item>
    /// <item><c>--setup-machine &lt;logs&gt;</c>: the elevated machine part of setup;</item>
    /// <item><c>--uninstall</c>: Settings → Apps → Uninstall;</item>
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
