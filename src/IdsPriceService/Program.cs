using Ids.Service;

namespace IdsPriceService;

internal static class Program
{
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
        using var app = new TrayApp(paths, settings, logs, log);
        Application.Run(app);
        return 0;
    }
}
