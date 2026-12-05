using Ids.Core.Time;

namespace Ids.Service;

/// <summary>When the daily update runs: 17:30 London time on weekdays, plus a catch-up as soon as a whole
/// session is missing (e.g. the PC was off on Friday evening and starts on Monday morning).</summary>
public static class Scheduler
{
    public static readonly TimeOnly DailyAt = new(17, 30);

    /// <param name="lastSession">The last session the store was brought up to; null before the first run.</param>
    public static bool IsDailyDue(DateTimeOffset now, DateOnly? lastSession)
    {
        var last = LondonCalendar.LastCompletedSession(now);
        if (lastSession is { } stored && stored >= last) return false;
        if (lastSession is null) return true;
        var local = LondonCalendar.ToLondonTime(now);
        return last < DateOnly.FromDateTime(local) || TimeOnly.FromDateTime(local) >= DailyAt;
    }

    public static readonly TimeSpan RetryAfter = TimeSpan.FromMinutes(30);
    public const int MaxAttempts = 4;

    /// <summary>A run that left some instruments failed (Yahoo hiccup, the network not up yet at start-up) is
    /// run again 30 minutes later, up to 3 times per session; up-to-date instruments are not fetched again.
    /// A run that failed as a whole saved no session, so <see cref="IsDailyDue"/> repeats it.</summary>
    public static bool IsRetryDue(DateTimeOffset now, RunRecord? last) =>
        last is { Failed: > 0, Problem: null } && last.Attempt < MaxAttempts && now - last.Finished >= RetryAfter;

    /// <summary>The next weekday 17:30 London time after now.</summary>
    public static DateTimeOffset NextCheck(DateTimeOffset now)
    {
        var local = LondonCalendar.ToLondonTime(now);
        for (var day = DateOnly.FromDateTime(local); ; day = day.AddDays(1))
        {
            if (!LondonCalendar.IsWeekday(day)) continue;
            var at = day.ToDateTime(DailyAt);
            if (at > local) return new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(at, LondonCalendar.Zone), TimeSpan.Zero);
        }
    }
}
