using System.Diagnostics;

namespace Ids.Classic.Safety;

/// <summary>The classic charting program, IdsWinV2.exe.</summary>
public static class ClassicProgram
{
    public const string ProcessName = "IdsWinV2";

    /// <summary>
    /// Until the Windows 11 test confirms that writes are safe while the program is open (spike S2 showed it
    /// under Wine only), the classic tables are written only while it is closed.
    /// </summary>
    public static bool IsRunning()
    {
        var running = Process.GetProcessesByName(ProcessName);
        foreach (var p in running) p.Dispose();
        return running.Length > 0;
    }
}
