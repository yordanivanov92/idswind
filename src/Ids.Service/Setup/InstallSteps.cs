using Microsoft.Extensions.Logging;

namespace Ids.Service.Setup;

/// <summary>The user part of setup (setup spec 6.2), one method per step; the Windows implementation is in the app.</summary>
public interface IInstallSteps
{
    /// <summary>Asks a running IDS Price Service to exit and waits for it.</summary>
    void StopRunningApp();
    /// <summary>Copies the setup file to the program folder and clears its downloaded-file mark.</summary>
    void CopyProgram(string sourceExe, InstallPaths p);
    /// <summary>mapping.csv and manual.html next to the program.</summary>
    void WriteFiles(InstallPaths p);
    /// <summary>IDS Charting's defaults where missing, the Price Tails values, autostart.</summary>
    void WriteSettings(InstallPaths p, ServiceSettings s);
    void CreateShortcuts(InstallPaths p);
    void WriteUninstallEntry(InstallPaths p);
    void StartApp(InstallPaths p);
}

public static class InstallSteps
{
    /// <summary>Runs the steps in order. If stopping the old copy or copying the program fails, nothing after it
    /// runs; any later step's failure is reported and the rest still run. Returns the problems (empty = done).</summary>
    public static IReadOnlyList<string> Run(IInstallSteps steps, string sourceExe, InstallPaths p, ServiceSettings s, ILogger log)
    {
        var problems = new List<string>();
        bool Step(string what, Action action)
        {
            try
            {
                action();
                return true;
            }
            catch (Exception e)
            {
                log.LogError(e, "Setup: {What} failed", what);
                problems.Add($"{what}: {e.Message}");
                return false;
            }
        }

        if (!Step("Closing the running IDS Price Service", steps.StopRunningApp)) return problems;
        if (!Step("Copying the program", () => steps.CopyProgram(sourceExe, p))) return problems;
        Step("Writing the price list and manual", () => steps.WriteFiles(p));
        Step("IDS Charting's settings", () => steps.WriteSettings(p, s));
        Step("Shortcuts", () => steps.CreateShortcuts(p));
        Step("The entry in Settings → Apps", () => steps.WriteUninstallEntry(p));
        Step("Starting IDS Price Service", () => steps.StartApp(p));
        log.LogInformation("Setup (user part) done in {Folder}: {Count} problems", p.ProgramFolder, problems.Count);
        return problems;
    }
}
