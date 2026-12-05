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
