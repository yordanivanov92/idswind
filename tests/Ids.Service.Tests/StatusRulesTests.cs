namespace Ids.Service.Tests;

public class StatusRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 4, 18, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Fri = new(2026, 12, 4);
    private static RunRecord Run(int failed = 0, int held = 0, bool pending = false, string? problem = null) =>
        new(Now.AddMinutes(-20), 10, 0, failed, held, pending ? 3 : 0, pending, problem);

    [Fact]
    public void Updating_is_amber() =>
        Assert.Equal(StatusLevel.Amber, StatusRules.Evaluate(true, Run(), Fri, Now).Level);

    [Fact]
    public void Clean_run_is_green_and_names_the_session()
    {
        var s = StatusRules.Evaluate(false, Run(), Fri, Now);
        Assert.Equal(StatusLevel.Green, s.Level);
        Assert.Contains("Fri 4 Dec", s.Text);
    }

    [Fact]
    public void Held_days_stay_green_but_are_mentioned()
    {
        var s = StatusRules.Evaluate(false, Run(held: 2), Fri, Now);
        Assert.Equal(StatusLevel.Green, s.Level);
        Assert.Contains("2 suspicious days held back", s.Text);
    }

    [Fact]
    public void Some_instruments_failing_is_amber() =>
        Assert.Equal(StatusLevel.Amber, StatusRules.Evaluate(false, Run(failed: 3), Fri, Now).Level);

    [Fact]
    public void Classic_update_waiting_for_the_program_to_close_is_amber()
    {
        var s = StatusRules.Evaluate(false, Run(pending: true), Fri, Now);
        Assert.Equal(StatusLevel.Amber, s.Level);
        Assert.Contains("Close IDS Charting", s.Text);
    }

    [Fact]
    public void Failed_run_is_red_with_the_reason()
    {
        var s = StatusRules.Evaluate(false, Run(problem: "no instrument could be updated"), Fri, Now);
        Assert.Equal(StatusLevel.Red, s.Level);
        Assert.Contains("no instrument could be updated", s.Text);
    }

    [Fact]
    public void Prices_more_than_a_day_behind_are_red_even_after_a_clean_run()
    {
        // e.g. the PC slept through the evening runs: Wednesday's prices on Friday evening.
        var s = StatusRules.Evaluate(false, Run(), new DateOnly(2026, 12, 2), Now);
        Assert.Equal(StatusLevel.Red, s.Level);
    }

    [Fact]
    public void No_run_yet_is_amber() =>
        Assert.Equal(StatusLevel.Amber, StatusRules.Evaluate(false, null, null, Now).Level);
}
