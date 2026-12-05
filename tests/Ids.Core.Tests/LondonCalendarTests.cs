using Ids.Core.Time;

namespace Ids.Core.Tests;

public class LondonCalendarTests
{
    private static readonly TimeZoneInfo London = TimeZoneInfo.FindSystemTimeZoneById("Europe/London");

    internal static DateTimeOffset Lon(int y, int m, int d, int h, int min)
    {
        var local = new DateTime(y, m, d, h, min, 0, DateTimeKind.Unspecified);
        return new DateTimeOffset(local, London.GetUtcOffset(local));
    }

    [Fact]
    public void Last_completed_session_rules()
    {
        Assert.Equal(new DateOnly(2026, 12, 3), LondonCalendar.LastCompletedSession(Lon(2026, 12, 4, 10, 0)));  // Fri morning -> Thu
        Assert.Equal(new DateOnly(2026, 12, 3), LondonCalendar.LastCompletedSession(Lon(2026, 12, 4, 17, 14)));  // 15-minute delayed close
        Assert.Equal(new DateOnly(2026, 12, 4), LondonCalendar.LastCompletedSession(Lon(2026, 12, 4, 17, 15)));
        Assert.Equal(new DateOnly(2026, 12, 4), LondonCalendar.LastCompletedSession(Lon(2026, 12, 5, 12, 0)));  // Sat -> Fri
        Assert.Equal(new DateOnly(2026, 12, 4), LondonCalendar.LastCompletedSession(Lon(2026, 12, 7, 9, 0)));   // Mon morning -> Fri
    }

    [Fact]
    public void Last_completed_session_uses_London_time_in_summer()
    {
        // 16:20Z on 2026-06-01 is 17:20 BST -> session complete; 16:10Z (17:10 BST) is not
        Assert.Equal(new DateOnly(2026, 6, 1),
            LondonCalendar.LastCompletedSession(new DateTimeOffset(2026, 6, 1, 16, 20, 0, TimeSpan.Zero)));
        Assert.Equal(new DateOnly(2026, 5, 29),
            LondonCalendar.LastCompletedSession(new DateTimeOffset(2026, 6, 1, 16, 10, 0, TimeSpan.Zero)));
        // 15:30Z is 16:30 BST -> not yet
        Assert.Equal(new DateOnly(2026, 5, 29),
            LondonCalendar.LastCompletedSession(new DateTimeOffset(2026, 6, 1, 15, 30, 0, TimeSpan.Zero)));
    }

    [Fact]
    public void To_London_date_across_DST()
    {
        Assert.Equal(new DateOnly(2026, 3, 27), LondonCalendar.ToLondonDate(new DateTimeOffset(2026, 3, 27, 8, 0, 0, TimeSpan.Zero)));
        Assert.Equal(new DateOnly(2026, 3, 30), LondonCalendar.ToLondonDate(new DateTimeOffset(2026, 3, 30, 7, 0, 0, TimeSpan.Zero)));
        Assert.Equal(new DateOnly(2026, 7, 1), LondonCalendar.ToLondonDate(new DateTimeOffset(2026, 6, 30, 23, 30, 0, TimeSpan.Zero)));
    }

    [Fact]
    public void Weekdays_skip_weekends_inclusive()
    {
        Assert.Equal(
            new[] { new DateOnly(2026, 12, 4), new DateOnly(2026, 12, 7), new DateOnly(2026, 12, 8) },
            LondonCalendar.Weekdays(new DateOnly(2026, 12, 4), new DateOnly(2026, 12, 8)));
        Assert.Empty(LondonCalendar.Weekdays(new DateOnly(2026, 12, 5), new DateOnly(2026, 12, 6)));
    }

    [Fact]
    public void Monday_and_month_keys()
    {
        Assert.Equal(new DateOnly(2026, 11, 30), LondonCalendar.MondayOf(new DateOnly(2026, 12, 4)));
        Assert.Equal(new DateOnly(2026, 11, 30), LondonCalendar.MondayOf(new DateOnly(2026, 11, 30)));
        Assert.Equal(new DateOnly(2026, 11, 30), LondonCalendar.MondayOf(new DateOnly(2026, 12, 6)));   // Sunday
        Assert.Equal(new DateOnly(2002, 12, 2), LondonCalendar.MonthKey(new DateOnly(2002, 12, 31)));  // 1 Dec 2002 was a Sunday
        Assert.Equal(new DateOnly(2005, 5, 2), LondonCalendar.MonthKey(new DateOnly(2005, 5, 15)));
        Assert.Equal(new DateOnly(2026, 12, 1), LondonCalendar.MonthKey(new DateOnly(2026, 12, 4)));
    }

    [Fact]
    public void BuiltInUkRulesMatchTheSystemZoneEveryHourAcrossTransitions()
    {
        var uk = LondonCalendar.UkRules();
        var sys = TimeZoneInfo.FindSystemTimeZoneById("Europe/London");
        for (int y = 2003; y <= 2030; y++)
            foreach (var month in new[] { 3, 10 })
                for (var t = new DateTimeOffset(y, month, 20, 0, 0, 0, TimeSpan.Zero); t.Month == month; t = t.AddMinutes(30))
                    Assert.Equal(TimeZoneInfo.ConvertTime(t, sys).DateTime, TimeZoneInfo.ConvertTime(t, uk).DateTime);
    }
}
