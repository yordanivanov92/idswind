using System.Diagnostics;

namespace IdsPriceService;

/// <summary>
/// How setup and uninstall ask a running IDS Price Service to exit: a named event the tray app waits on.
/// The tray app's single-instance mutex tells whether one is running.
/// </summary>
internal static class AppSignal
{
    public const string RunningMutex = @"Local\IDS Price Service";
    public const string ExitEvent = @"Local\IDS Price Service Exit";

    /// <summary>The tray app's listener: calls <paramref name="onExit"/> (on a worker thread) when asked to exit.</summary>
    public static EventWaitHandle Listen(Action onExit)
    {
        var handle = new EventWaitHandle(false, EventResetMode.AutoReset, ExitEvent);
        ThreadPool.RegisterWaitForSingleObject(handle, (_, _) => onExit(), null, Timeout.Infinite, executeOnlyOnce: true);
        return handle;
    }

    public static bool IsRunning() => Mutex.TryOpenExisting(RunningMutex, out var m) && Dispose(m);

    /// <summary>Asks a running tray app to exit and waits until it has (and its process is gone).</summary>
    public static void StopAndWait(TimeSpan wait)
    {
        if (IsRunning() && EventWaitHandle.TryOpenExisting(ExitEvent, out var e))
            using (e) e.Set();
        var until = DateTime.UtcNow + wait;
        while (IsRunning() || Others().Any())
        {
            if (DateTime.UtcNow > until) throw new TimeoutException("IDS Price Service did not close: choose Exit from its dot by the clock, then try again");
            Thread.Sleep(250);
        }
    }

    private static IEnumerable<Process> Others() =>
        Process.GetProcessesByName("IdsPriceService").Where(p => p.Id != Environment.ProcessId);

    private static bool Dispose(Mutex m) { m.Dispose(); return true; }
}
