namespace Ids.Service.Tests;

public class SchedulerTests
{
    private static readonly DateOnly Thu = new(2026, 12, 3), Fri = new(2026, 12, 4);

    /// <summary>December: London time = UTC.</summary>
    private static DateTimeOffset Utc(int month, int day, int hour, int minute = 0) => new(2026, month, day, hour, minute, 0, TimeSpan.Zero);

    [Fact]
    public void Due_at_1730_London_weekday() => Assert.True(Scheduler.IsDailyDue(Utc(12, 4, 17, 30), Thu));

    [Fact]
    public void Not_due_at_1729() => Assert.False(Scheduler.IsDailyDue(Utc(12, 4, 17, 29), Thu));

    [Fact]
    public void Not_due_again_once_the_session_is_stored() => Assert.False(Scheduler.IsDailyDue(Utc(12, 4, 22, 0), Fri));

    [Fact]
    public void Not_due_on_Saturday() => Assert.False(Scheduler.IsDailyDue(Utc(12, 5, 18, 0), Fri));

    [Fact]
    public void Catch_up_due_on_Monday_morning_when_Friday_missing() => Assert.True(Scheduler.IsDailyDue(Utc(12, 7, 9, 0), Thu));

    [Fact]
    public void Monday_morning_with_Friday_stored_waits_for_the_evening() => Assert.False(Scheduler.IsDailyDue(Utc(12, 7, 9, 0), Fri));

    [Fact]
    public void Catch_up_at_start_up_after_a_week_off() => Assert.True(Scheduler.IsDailyDue(Utc(12, 14, 8, 0), Thu));

    [Fact]
    public void Due_time_respects_BST()
    {
        var friday = new DateOnly(2026, 5, 29);
        Assert.False(Scheduler.IsDailyDue(Utc(6, 1, 16, 29), friday));
        Assert.True(Scheduler.IsDailyDue(Utc(6, 1, 16, 30), friday));   // 17:30 London
    }

    [Fact]
    public void First_run_is_due_at_once_even_at_the_weekend() => Assert.True(Scheduler.IsDailyDue(Utc(12, 6, 3, 0), null));

    [Theory]
    [InlineData("2026-12-04T17:00:00Z", "2026-12-04T17:30:00Z")]   // later today
    [InlineData("2026-12-04T17:30:00Z", "2026-12-07T17:30:00Z")]   // Friday's has started: Monday
    [InlineData("2026-12-05T12:00:00Z", "2026-12-07T17:30:00Z")]   // weekend
    [InlineData("2026-06-01T10:00:00Z", "2026-06-01T16:30:00Z")]   // BST
    [InlineData("2026-03-27T18:00:00Z", "2026-03-30T16:30:00Z")]   // over the change to BST (29 March)
    public void NextCheck_is_the_next_weekday_1730_London(string now, string expected) =>
        Assert.Equal(DateTimeOffset.Parse(expected), Scheduler.NextCheck(DateTimeOffset.Parse(now)));
}
