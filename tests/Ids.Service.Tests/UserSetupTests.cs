using Ids.Service.Setup;
using Microsoft.Extensions.Logging.Abstractions;

namespace Ids.Service.Tests;

public class UserSetupTests
{
    private sealed class Recorder(string? failAt = null) : IInstallSteps
    {
        public List<string> Calls { get; } = new();
        private void Do(string step)
        {
            Calls.Add(step);
            if (step == failAt) throw new IOException($"{step} failed");
        }
        public void StopRunningApp() => Do("stop");
        public void CopyProgram(string sourceExe, InstallPaths p) => Do("copy");
        public void WriteFiles(InstallPaths p) => Do("files");
        public void WriteSettings(InstallPaths p, ServiceSettings s) => Do("settings");
        public void CreateShortcuts(InstallPaths p) => Do("shortcuts");
        public void WriteUninstallEntry(InstallPaths p) => Do("uninstall entry");
        public void StartApp(InstallPaths p) => Do("start");
    }

    private static readonly InstallPaths Paths = new("/programs/IDS Price Service");

    [Fact]
    public void Install_asks_the_running_app_to_exit_before_copying()
    {
        var r = new Recorder();
        Assert.Empty(InstallSteps.Run(r, "/downloads/IDS Setup.exe", Paths, new ServiceSettings(), NullLogger.Instance));
        Assert.Equal(["stop", "copy", "files", "settings", "shortcuts", "uninstall entry", "start"], r.Calls);
    }

    [Fact]
    public void A_failed_copy_stops_before_settings_and_start()
    {
        var r = new Recorder(failAt: "copy");
        var problems = InstallSteps.Run(r, "/downloads/IDS Setup.exe", Paths, new ServiceSettings(), NullLogger.Instance);
        Assert.Equal(["stop", "copy"], r.Calls);
        Assert.Single(problems);
        Assert.Contains("copy failed", problems[0]);
    }

    [Fact]
    public void A_failed_shortcut_is_reported_and_the_rest_still_runs()
    {
        var r = new Recorder(failAt: "shortcuts");
        var problems = InstallSteps.Run(r, "/downloads/IDS Setup.exe", Paths, new ServiceSettings(), NullLogger.Instance);
        Assert.Equal(["stop", "copy", "files", "settings", "shortcuts", "uninstall entry", "start"], r.Calls);
        Assert.Single(problems);
    }
}
