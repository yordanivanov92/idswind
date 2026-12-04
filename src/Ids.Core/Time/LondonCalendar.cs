namespace Ids.Core.Time;

/// <summary>Dates and sessions on the London Stock Exchange clock (Europe/London, DST-aware).</summary>
public static class LondonCalendar
{
    public static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/London");

    /// <summary>London time at which a session's daily bar is treated as final.</summary>
    public static readonly TimeOnly SessionFinal = new(16, 35);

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

    /// <summary>Today if it is a weekday and London time is at or after 16:35, else the previous weekday.</summary>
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
