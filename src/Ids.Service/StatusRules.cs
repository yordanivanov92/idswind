using System.Globalization;
using Ids.Core.Time;

namespace Ids.Service;

public enum StatusLevel { Green, Amber, Red }

public sealed record ServiceStatus(StatusLevel Level, string Text);

/// <summary>The outcome of one update run, kept in the store so the tray shows it after a restart.</summary>
/// <param name="Problem">Why the run failed (red), or why the classic tables could not be written.</param>
/// <param name="Attempt">The how-manyth run for the same session (1 = the first).</param>
public sealed record RunRecord(DateTimeOffset Finished, int Updated, int Added, int Failed, int Held, int Deferred,
    bool ClassicPending, string? Problem, int Attempt = 1);

/// <summary>The tray icon: green = up to date; amber = updating, waiting or some instruments failed;
/// red = the last update failed or the prices are more than a session behind.</summary>
public static class StatusRules
{
    private static readonly CultureInfo Uk = CultureInfo.GetCultureInfo("en-GB");

    public static ServiceStatus Evaluate(bool running, RunRecord? last, DateOnly? lastSession, DateTimeOffset now)
    {
        if (running) return new(StatusLevel.Amber, "Updating prices…");
        if (last is null) return new(StatusLevel.Amber, "Waiting for the first update");
        if (last.Problem is not null) return new(StatusLevel.Red, "Last update failed: " + last.Problem);
        var session = lastSession?.ToString("ddd d MMM", Uk) ?? "nothing yet";
        if (lastSession is null || lastSession < LondonCalendar.PreviousWeekday(LondonCalendar.LastCompletedSession(now)))
            return new(StatusLevel.Red, $"Prices stop at {session}: the updates have not worked for more than a day");
        if (last.ClassicPending)
            return new(StatusLevel.Amber, $"Prices to {session} are downloaded. Close IDS Charting to finish the update");
        if (last.Failed > 0)
            return new(StatusLevel.Amber, $"Prices to {session}; {last.Failed} instruments failed (see the log)");
        var held = last.Held > 0 ? $"; {last.Held} suspicious days held back" : "";
        return new(StatusLevel.Green, $"Prices up to date ({session}){held}");
    }
}
