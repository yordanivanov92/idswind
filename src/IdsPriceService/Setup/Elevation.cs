using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using Ids.Service;
using Ids.Service.Setup;
using Microsoft.Extensions.Logging;

namespace IdsPriceService;

/// <summary>
/// The one administrator prompt: setup starts this same file elevated with <c>--setup-machine &lt;logs folder&gt;</c>.
/// The elevated copy does only the machine part and writes what it could not fix to a file in that folder.
/// </summary>
internal static class Elevation
{
    public const int Refused = -1;
    private const string ResultFile = "setup-machine.txt";

    /// <summary>Runs the machine part elevated and waits. Returns its problems, or null when the prompt was refused.</summary>
    public static IReadOnlyList<string>? RunMachinePart(string logsFolder)
    {
        Directory.CreateDirectory(logsFolder);
        var result = Path.Combine(logsFolder, ResultFile);
        File.Delete(result);
        var start = new ProcessStartInfo(Environment.ProcessPath!, $"--setup-machine \"{logsFolder}\"")
        {
            UseShellExecute = true,
            Verb = "runas",
            WorkingDirectory = Path.GetTempPath(),
        };
        try
        {
            using var p = Process.Start(start)!;
            p.WaitForExit();
        }
        catch (Win32Exception e) when (e.NativeErrorCode == 1223)   // the user said No
        {
            return null;
        }
        catch (Win32Exception e)   // e.g. started from a network drive the administrator account cannot see
        {
            return [$"Windows could not start the part of setup that needs administrator rights ({e.Message}). " +
                "Copy IDS Setup.exe to this PC (for example to Downloads) and run it from there."];
        }
        return File.Exists(result)
            ? File.ReadAllLines(result).Where(l => l.Length > 0).ToList()
            : ["The part of setup that needs administrator rights did not finish. Please press Install again."];
    }

    /// <summary>The elevated side (<c>--setup-machine</c>). Exit code: the number of problems.</summary>
    public static int MachinePart(string logsFolder)
    {
        using var logs = new FileLoggerProvider(logsFolder, TimeProvider.System);
        var log = logs.CreateLogger("setup");
        IReadOnlyList<string> problems;
        try
        {
            using var hklm = WindowsRegistryKey.LocalMachine32(writable: true);
            problems = MachineSetup.Run(MachinePaths.Default, hklm, Payload.Ids(),
                BdePayload.FromResources(Assembly.GetExecutingAssembly()), RegisterHelper, GrantUsers, log);
        }
        catch (Exception e)
        {
            log.LogError(e, "Setup (machine part) failed");
            problems = [$"Setup stopped: {e.Message}"];
        }
        foreach (var p in problems) log.LogWarning("Setup (machine part): {Problem}", p);
        File.WriteAllLines(Path.Combine(logsFolder, ResultFile), problems.Count == 0 ? [""] : problems);
        return problems.Count;
    }

    private static void RegisterHelper(string exe) => Run(exe, "/regserver", Path.GetDirectoryName(exe)!);

    /// <summary>Users get modify rights on C:\IDSWin (inherited), as the old setup script did.</summary>
    private static void GrantUsers(string folder) => Run("icacls.exe", $"\"{folder}\" /grant *S-1-5-32-545:(OI)(CI)M /T /Q", folder);

    private static void Run(string exe, string args, string folder)
    {
        using var p = Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = folder })!;
        if (!p.WaitForExit(120_000)) throw new TimeoutException($"{Path.GetFileName(exe)} did not finish");
    }
}

/// <summary>The carried IDS folder.</summary>
internal static class Payload
{
    public const string IdsResource = "payload/idswin.zip";

    public static Func<Stream>? Ids()
    {
        var asm = Assembly.GetExecutingAssembly();
        return asm.GetManifestResourceInfo(IdsResource) is null ? null : () => asm.GetManifestResourceStream(IdsResource)!;
    }
}
