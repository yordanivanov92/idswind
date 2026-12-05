namespace Ids.Service.Tests;

public class SchedulerTests
{
    private static readonly DateOnly Thu = new(2026, 12, 3), Fri = new(2026, 12, 4);

    /// <summary>December: London time = UTC.</summary>
    private static DateTimeOffset Utc(int month, int day, int hour, int minute = 0) => new(2026, month, day, hour, minute, 0, TimeSpan.Zero);

    private static RunRecord Ran(DateTimeOffset finished, int failed, int attempt, string? problem = null) =>
        new(finished, 300, 0, failed, 0, 0, false, problem, attempt);

    [Fact]
    public void Failed_instruments_are_retried_30_minutes_later_up_to_three_times()
    {
        var done = Utc(12, 4, 17, 40);
        Assert.False(Scheduler.IsRetryDue(Utc(12, 4, 18, 9), Ran(done, 2, 1)));
        Assert.True(Scheduler.IsRetryDue(Utc(12, 4, 18, 10), Ran(done, 2, 1)));
        Assert.True(Scheduler.IsRetryDue(Utc(12, 4, 18, 10), Ran(done, 2, 3)));
        Assert.False(Scheduler.IsRetryDue(Utc(12, 4, 18, 10), Ran(done, 2, 4)));
        Assert.False(Scheduler.IsRetryDue(Utc(12, 4, 18, 10), Ran(done, 0, 1)));
        Assert.False(Scheduler.IsRetryDue(Utc(12, 4, 18, 10), null));
    }

    [Fact]
    public void A_run_that_failed_as_a_whole_is_retried_by_the_daily_rule_not_this_one() =>
        Assert.False(Scheduler.IsRetryDue(Utc(12, 4, 19, 0), Ran(Utc(12, 4, 17, 40), 0, 1, "Yahoo Finance did not answer")));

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

public class ClassicRewriteTests
{
    private static readonly DateOnly Original = new(2003, 10, 3);

    [Fact]
    public void Original_folder_and_a_store_with_prices_needs_writing_now() =>
        Assert.True(Scheduler.IsClassicRewriteDue(storeHasPrices: true, [Original, Original.AddDays(-400)]));

    [Fact]
    public void A_folder_the_service_has_written_does_not() =>
        Assert.False(Scheduler.IsClassicRewriteDue(storeHasPrices: true, [Original, new DateOnly(2026, 12, 4)]));

    [Fact]
    public void An_empty_store_waits_for_the_first_download() =>
        Assert.False(Scheduler.IsClassicRewriteDue(storeHasPrices: false, [Original]));

    [Fact]
    public void No_ids_tables_means_nothing_to_write() =>
        Assert.False(Scheduler.IsClassicRewriteDue(storeHasPrices: true, []));
}
