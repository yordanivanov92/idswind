using Ids.Service;
using Microsoft.Extensions.Logging;

namespace IdsPriceService;

internal static class Program
{
    /// <summary>This program's version (set by the build: tools/build-setup.sh passes SetupVersion).</summary>
    public static Version Version { get; } = typeof(Program).Assembly.GetName().Version ?? new Version(1, 0, 0);

    /// <summary>
    /// No arguments: the tray app (one per user). The install scripts call:
    /// <list type="bullet">
    /// <item><c>--install</c>: point Price Tails at the bridge (old values kept) and start with Windows;</item>
    /// <item><c>--uninstall</c>: put the old Price Tails values back and stop starting with Windows.</item>
    /// </list>
    /// Exit code 0 on success.
    /// </summary>
    [STAThread]
    private static int Main(string[] args)
    {
        var paths = ServicePaths.Default;
        Directory.CreateDirectory(paths.Root);
        var settings = ServiceSettings.Load(paths.Settings);
        using var logs = new FileLoggerProvider(paths.Logs, TimeProvider.System);
        var log = logs.CreateLogger("service");

        switch (args.FirstOrDefault()?.ToLowerInvariant())
        {
            case "--install":
                return Setup.Install(settings, Environment.ProcessPath!, log);
            case "--uninstall":
                return Setup.Uninstall(log);
        }

        using var single = new Mutex(true, @"Local\IDS Price Service", out var first);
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
