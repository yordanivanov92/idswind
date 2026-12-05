using Ids.Service;
using Microsoft.Extensions.Logging;

namespace IdsPriceService;

/// <summary>The registry part of installing: HKCU only, so it runs as the user who uses IDS Charting.</summary>
internal static class Setup
{
    public static int Install(ServiceSettings settings, string exePath, ILogger log)
    {
        try
        {
            using (var ids = WindowsRegistryKey.CurrentUser(PriceTailsSettings.KeyPath))
                PriceTailsSettings.Apply(ids, settings.Port);
            using (var run = WindowsRegistryKey.CurrentUser(Autostart.RunKeyPath))
                Autostart.Enable(run, exePath);
            log.LogInformation("Installed: Price Tails now use 127.0.0.1:{Port}; starts with Windows ({Exe})", settings.Port, exePath);
            return 0;
        }
        catch (Exception e)
        {
            log.LogError(e, "Install failed");
            return 1;
        }
    }

    public static int Uninstall(ILogger log)
    {
        try
        {
            bool restored;
            using (var ids = WindowsRegistryKey.CurrentUser(PriceTailsSettings.KeyPath))
                restored = PriceTailsSettings.Restore(ids);
            using (var run = WindowsRegistryKey.CurrentUser(Autostart.RunKeyPath))
                Autostart.Disable(run);
            log.LogInformation("Uninstalled: {What}; no longer starts with Windows",
                restored ? "the previous Price Tails settings are back" : "no saved Price Tails settings to put back");
            return 0;
        }
        catch (Exception e)
        {
            log.LogError(e, "Uninstall failed");
            return 1;
        }
    }
}
