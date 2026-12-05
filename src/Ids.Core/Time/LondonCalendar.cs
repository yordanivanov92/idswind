namespace Ids.Core.Time;

/// <summary>Dates and sessions on the London Stock Exchange clock (Europe/London, DST-aware).</summary>
public static class LondonCalendar
{
    public static readonly TimeZoneInfo Zone = FindZone();

    /// <summary>"Europe/London" needs ICU on Windows; fall back to the Windows id, then to the UK rules
    /// themselves (BST from the last Sunday of March 01:00 UTC to the last Sunday of October 01:00 UTC).</summary>
    private static TimeZoneInfo FindZone()
    {
        foreach (var id in new[] { "Europe/London", "GMT Standard Time" })
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
            catch (Exception e) when (e is TimeZoneNotFoundException or InvalidTimeZoneException) { }
        }
        return UkRules();
    }

    internal static TimeZoneInfo UkRules()
    {
        var start = TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 1, 0, 0), 3, 5, DayOfWeek.Sunday);
        var end = TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 2, 0, 0), 10, 5, DayOfWeek.Sunday);
        var rule = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(DateTime.MinValue.Date, DateTime.MaxValue.Date, TimeSpan.FromHours(1), start, end);
        return TimeZoneInfo.CreateCustomTimeZone("UK", TimeSpan.Zero, "UK", "GMT", "BST", [rule]);
    }

    /// <summary>London time at which a session's daily bar is treated as final: the closing auction ends at
    /// 16:35 and the free feed is about 15 minutes behind.</summary>
    public static readonly TimeOnly SessionFinal = new(17, 15);

    public static DateTime ToLondonTime(DateTimeOffset t) => TimeZoneInfo.ConvertTime(t, Zone).DateTime;

    public static DateOnly ToLondonDate(DateTimeOffset t) => DateOnly.FromDateTime(ToLondonTime(t));

    public static bool IsWeekday(DateOnly d) => d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday);

    public static IEnumerable<DateOnly> Weekdays(DateOnly from, DateOnly to)
    {
        for (var d = from; d <= to; d = d.AddDays(1))
            if (IsWeekday(d)) yield return d;
    }

    public static DateOnly PreviousWeekday(DateOnly d)
    {
        do d = d.AddDays(-1); while (!IsWeekday(d));
        return d;
    }

    /// <summary>Today if it is a weekday and London time is at or after 17:15, else the previous weekday.</summary>
    public static DateOnly LastCompletedSession(DateTimeOffset now)
    {
        var local = ToLondonTime(now);
        var today = DateOnly.FromDateTime(local);
        if (IsWeekday(today) && TimeOnly.FromDateTime(local) >= SessionFinal) return today;
        return PreviousWeekday(today);
    }

    public static DateOnly MondayOf(DateOnly d) => d.AddDays(-(((int)d.DayOfWeek + 6) % 7));

    /// <summary>The classic program's monthly key: the first weekday of the month.</summary>
    public static DateOnly MonthKey(DateOnly d)
    {
        var first = new DateOnly(d.Year, d.Month, 1);
        while (!IsWeekday(first)) first = first.AddDays(1);
        return first;
    }
}
