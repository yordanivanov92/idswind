using Ids.Core.Mapping;
using Ids.Core.Model;
using Ids.Core.Store;
using Ids.Core.Sync;
using Ids.Core.Universe;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace Ids.Core.Tests;

public sealed class SyncEngineTests : IDisposable
{
    private static readonly DateOnly Fri = new(2026, 12, 4), Thu = new(2026, 12, 3), Wed = new(2026, 12, 2),
        Tue = new(2026, 12, 1), Mon = new(2026, 11, 30);

    private readonly string _path = Path.Combine(Path.GetTempPath(), $"sync-{Guid.NewGuid():N}.db");
    private readonly PriceStore _store;
    private readonly FakeProvider _provider = new();
    private readonly FakeClassicSink _classic = new();
    private FakeTimeProvider _clock = new();
    private readonly List<UniverseEntry> _universe = [];
    private readonly Dictionary<string, MappingEntry> _mapping = new(StringComparer.OrdinalIgnoreCase);

    public SyncEngineTests()
    {
        _store = new PriceStore(_path);
        At(Fri, 18);
    }

    public void Dispose()
    {
        _store.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        foreach (var f in new[] { _path, _path + "-wal", _path + "-shm" }) File.Delete(f);
    }

    /// <summary>December: London time = UTC.</summary>
    private void At(DateOnly day, int hour) => _clock = new FakeTimeProvider(new DateTimeOffset(day.ToDateTime(new TimeOnly(hour, 0)), TimeSpan.Zero));

    private void Universe(params string[] symbols)
    {
        _universe.Clear();
        foreach (var s in symbols) _universe.Add(new UniverseEntry(s, s + " name", "Stock", "FTSE100"));
    }

    private Task<SyncReport> Run(SyncMode mode = SyncMode.Daily) =>
        new SyncEngine(_provider, _store, _ => Task.FromResult<IReadOnlyList<UniverseEntry>>(_universe.ToList()), _mapping,
            _classic, _clock, NullLogger.Instance).RunAsync(mode, CancellationToken.None);

    private void Seed(string symbol, DateOnly from, DateOnly to, decimal price = 500m)
    {
        _store.UpsertInstrument(new Instrument(symbol, symbol + " name", "Stock", "GBp", null, from, true));
        _store.UpsertDailyBars(symbol, FakeProvider.Weekdays(from, to, _ => price));
        _store.SetMeta(SyncEngine.ClassicDoneKey(symbol), to.ToString("yyyy-MM-dd"));   // as a previous run would leave it
    }

    [Fact]
    public async Task Backfill_new_instrument_fetches_12_months()
    {
        Universe("ISF.L");
        _provider.Bars["ISF.L"] = FakeProvider.Weekdays(new DateOnly(2024, 1, 1), Fri, _ => 800m);

        var report = await Run(SyncMode.Backfill);

        Assert.Equal(("ISF.L", new DateOnly(2025, 12, 4), Fri), Assert.Single(_provider.Calls));
        Assert.Equal(new DateOnly(2025, 12, 4), _store.GetDailyBars("ISF.L")[0].Date);
        var i = Assert.Single(_store.GetInstruments());
        Assert.Equal(new Instrument("ISF.L", "ISF.L name", "Stock", "GBp", null, new DateOnly(2025, 12, 4), true), i);
        Assert.Equal(1, report.Added);
        Assert.Equal(0, report.Failed);
        Assert.Equal(_store.GetDailyBars("ISF.L"), Assert.Single(_classic.Calls).History);
    }

    [Fact]
    public async Task Backfill_linked_instrument_starts_at_overlap_start_with_its_ids_key()
    {
        Universe("BARC.L");
        _mapping["BARC.L"] = new MappingEntry("BARC.L", "LO,0001", "link", 0.92m, "");
        _provider.Bars["BARC.L"] = FakeProvider.Weekdays(new DateOnly(2003, 1, 1), Fri, _ => 430m);

        await Run(SyncMode.Backfill);

        Assert.Equal(new DateOnly(2003, 9, 1), Assert.Single(_provider.Calls).From);
        Assert.Equal("LO,0001", Assert.Single(_store.GetInstruments()).IdsKey);
        Assert.Equal(new DateOnly(2003, 9, 1), _store.GetDailyBars("BARC.L")[0].Date);
        Assert.Equal("LO,0001", Assert.Single(_classic.Calls).Instrument.IdsKey);
    }

    [Fact]
    public async Task Daily_run_before_close_writes_only_up_to_previous_session()
    {
        Universe("BARC.L");
        Seed("BARC.L", new DateOnly(2026, 11, 2), Wed);
        _provider.Bars["BARC.L"] = FakeProvider.Weekdays(new DateOnly(2026, 11, 2), Fri, _ => 500m);
        At(Fri, 10);

        var report = await Run();

        Assert.Equal(Thu, Assert.Single(_provider.Calls).To);
        Assert.Equal(Thu, _store.GetLastDailyDate("BARC.L"));
        Assert.Equal(1, report.Updated);
    }

    [Fact]
    public async Task Daily_catches_up_missed_days()
    {
        Universe("BARC.L");
        Seed("BARC.L", new DateOnly(2026, 11, 2), Mon);
        _provider.Bars["BARC.L"] = FakeProvider.Weekdays(new DateOnly(2026, 11, 2), Fri, _ => 500m);
        At(Thu, 18);

        await Run();

        Assert.Equal(new[] { Tue, Wed, Thu }, _store.GetDailyBars("BARC.L", Tue).Select(b => b.Date));
    }

    [Fact]
    public async Task Up_to_date_instrument_is_not_fetched_again()
    {
        Universe("BARC.L");
        _provider.Bars["BARC.L"] = FakeProvider.Weekdays(new DateOnly(2025, 1, 1), Fri, _ => 500m);
        await Run(SyncMode.Backfill);
        _provider.Calls.Clear();
        _classic.Calls.Clear();

        var report = await Run();

        Assert.Empty(_provider.Calls);
        Assert.Empty(_classic.Calls);
        Assert.Equal(new SyncReport(0, 0, 0, 0, 0, []), report with { Errors = [] });
    }

    [Fact]
    public async Task Split_after_last_date_triggers_full_resync()
    {
        Universe("BARC.L");
        _provider.Bars["BARC.L"] = FakeProvider.Weekdays(new DateOnly(2025, 1, 1), Wed, _ => 500m);
        At(Wed, 18);
        await Run(SyncMode.Backfill);
        _classic.Calls.Clear();

        // 2-for-1 split on Thursday: Yahoo now shows the whole history halved
        _provider.Bars["BARC.L"] = FakeProvider.Weekdays(new DateOnly(2025, 1, 1), Thu, _ => 250m);
        _provider.Splits["BARC.L"] = [new SplitEvent(Thu, 2, 1)];
        At(Thu, 18);
        var report = await Run();

        Assert.Equal(1, report.Resynced);
        Assert.All(_store.GetDailyBars("BARC.L"), b => Assert.Equal(250m, b.Close));
        Assert.Equal(new DateOnly(2025, 12, 2), _provider.Calls[^1].From);  // the instrument's own history start
        Assert.Single(_store.GetSplits("BARC.L"));
        var call = Assert.Single(_classic.Calls);
        Assert.Equal(_store.GetDailyBars("BARC.L"), call.History);
    }

    [Fact]
    public async Task Resync_that_returns_a_shorter_history_is_not_applied()
    {
        Universe("BARC.L");
        _provider.Bars["BARC.L"] = FakeProvider.Weekdays(new DateOnly(2025, 1, 1), Wed, _ => 500m);
        At(Wed, 18);
        await Run(SyncMode.Backfill);

        // Yahoo reports a split but now has only the last two months
        _provider.Bars["BARC.L"] = FakeProvider.Weekdays(new DateOnly(2026, 10, 1), Thu, _ => 250m);
        _provider.Splits["BARC.L"] = [new SplitEvent(Thu, 2, 1)];
        At(Thu, 18);
        var report = await Run();

        Assert.Equal((0, 1), (report.Resynced, report.Failed));
        Assert.Equal(new DateOnly(2025, 12, 2), _store.GetDailyBars("BARC.L")[0].Date);
        Assert.Equal(500m, _store.GetDailyBars("BARC.L")[0].Close);
    }

    [Fact]
    public async Task Resync_holds_back_glitches_like_a_first_download()
    {
        Universe("BARC.L");
        _provider.Bars["BARC.L"] = FakeProvider.Weekdays(new DateOnly(2025, 1, 1), Wed, _ => 500m);
        At(Wed, 18);
        await Run(SyncMode.Backfill);

        var glitch = new DateOnly(2026, 6, 10);
        _provider.Bars["BARC.L"] = FakeProvider.Weekdays(new DateOnly(2025, 1, 1), Thu, d => d == glitch ? 25000m : 250m);
        _provider.Splits["BARC.L"] = [new SplitEvent(Thu, 2, 1)];
        At(Thu, 18);
        await Run();

        Assert.Empty(_store.GetDailyBars("BARC.L", glitch, glitch));
        Assert.Contains(_store.GetHeldDays("BARC.L"), h => h.Date == glitch);
    }

    [Fact]
    public async Task Unannounced_consolidation_that_changed_yahoo_history_triggers_resync()
    {
        Universe("BARC.L");
        Seed("BARC.L", new DateOnly(2026, 10, 1), Wed);
        // Yahoo adjusted its history x10 (10-to-1 consolidation) without a split event
        _provider.Bars["BARC.L"] = FakeProvider.Weekdays(new DateOnly(2026, 10, 1), Thu, _ => 5000m);
        At(Thu, 18);

        var report = await Run();

        Assert.Equal(1, report.Resynced);
        Assert.Equal(0, report.Held);
        Assert.All(_store.GetDailyBars("BARC.L"), b => Assert.Equal(5000m, b.Close));
    }

    [Fact]
    public async Task Pence_pound_glitch_without_split_is_held_back()
    {
        Universe("BARC.L");
        Seed("BARC.L", new DateOnly(2026, 10, 1), Wed);
        _provider.Bars["BARC.L"] = FakeProvider.Weekdays(new DateOnly(2026, 10, 1), Wed, _ => 500m);
        _provider.Bars["BARC.L"].Add(FakeProvider.Bar(Thu, 5m));   // quoted in pounds by mistake
        At(Thu, 18);

        var report = await Run();

        Assert.Equal(1, report.Held);
        Assert.Equal(Wed, _store.GetLastDailyDate("BARC.L"));
        Assert.Equal(Thu, Assert.Single(_store.GetHeldDays("BARC.L")).Date);
        Assert.Empty(_classic.Calls);

        // Yahoo corrects Thursday; Friday arrives
        _provider.Bars["BARC.L"][^1] = FakeProvider.Bar(Thu, 505m);
        _provider.Bars["BARC.L"].Add(FakeProvider.Bar(Fri, 510m));
        At(Fri, 18);
        report = await Run();

        Assert.Equal(0, report.Held);
        Assert.Empty(_store.GetHeldDays("BARC.L"));
        Assert.Equal(new[] { 505m, 510m }, _store.GetDailyBars("BARC.L", Thu).Select(b => b.Close!.Value));
    }

    [Fact]
    public async Task Glitch_followed_by_normal_day_holds_only_the_glitch()
    {
        Universe("BARC.L");
        Seed("BARC.L", new DateOnly(2026, 10, 1), Wed);
        _provider.Bars["BARC.L"] = FakeProvider.Weekdays(new DateOnly(2026, 10, 1), Wed, _ => 500m);
        _provider.Bars["BARC.L"].Add(FakeProvider.Bar(Thu, 5m));
        _provider.Bars["BARC.L"].Add(FakeProvider.Bar(Fri, 502m));

        var report = await Run();

        Assert.Equal(1, report.Held);
        Assert.Equal(Fri, _store.GetLastDailyDate("BARC.L"));
        Assert.DoesNotContain(_store.GetDailyBars("BARC.L"), b => b.Date == Thu);
    }

    [Fact]
    public async Task Stray_high_that_reverts_the_next_day_is_held_back()
    {
        // Yahoo's RR.L 2022-12-14: high 239.70 with open/close 90.28/90.29; the mid jumps +81%, and the next day's
        // -45% back is under 50%, yet it returns to the OLD level, so it does not confirm the spike
        Universe("BARC.L");
        _provider.Bars["BARC.L"] = FakeProvider.Weekdays(new DateOnly(2026, 1, 1), Wed, _ => 91m);
        _provider.Bars["BARC.L"].Add(new DailyBar(Thu, 90.28m, 239.70m, 89.51m, 90.29m, 1000));
        _provider.Bars["BARC.L"].Add(FakeProvider.Bar(Fri, 89.9m));

        var report = await Run(SyncMode.Backfill);

        Assert.Equal(1, report.Held);
        Assert.DoesNotContain(_store.GetDailyBars("BARC.L"), b => b.Date == Thu);
        Assert.Equal(Fri, _store.GetLastDailyDate("BARC.L"));
    }

    [Fact]
    public async Task Genuine_crash_is_held_once_then_accepted_when_the_next_day_confirms_it()
    {
        Universe("BARC.L");
        Seed("BARC.L", new DateOnly(2026, 10, 1), Wed);
        _provider.Bars["BARC.L"] = FakeProvider.Weekdays(new DateOnly(2026, 10, 1), Wed, _ => 500m);
        _provider.Bars["BARC.L"].Add(FakeProvider.Bar(Thu, 180m));   // -64% profit warning
        At(Thu, 18);
        Assert.Equal(1, (await Run()).Held);

        _provider.Bars["BARC.L"].Add(FakeProvider.Bar(Fri, 175m));
        At(Fri, 18);
        var report = await Run();

        Assert.Equal(0, report.Held);
        Assert.Equal(new[] { 180m, 175m }, _store.GetDailyBars("BARC.L", Thu).Select(b => b.Close!.Value));
    }

    [Fact]
    public async Task Failure_on_one_instrument_does_not_stop_others()
    {
        Universe("BAD.L", "BARC.L");
        _provider.Failing.Add("BAD.L");
        _provider.Bars["BARC.L"] = FakeProvider.Weekdays(new DateOnly(2026, 1, 1), Fri, _ => 500m);

        var report = await Run(SyncMode.Backfill);

        Assert.Equal(1, report.Failed);
        Assert.Equal(1, report.Added);
        Assert.Contains(report.Errors, e => e.Contains("BAD.L") && e.Contains("HTTP 404"));
        Assert.Equal(Fri, _store.GetLastDailyDate("BARC.L"));
    }

    [Fact]
    public async Task Yahoo_not_answering_for_five_instruments_in_a_row_stops_the_run()
    {
        string[] all = ["A.L", "B.L", "C.L", "D.L", "E.L", "F.L", "G.L"];
        Universe(all);
        foreach (var s in all) _provider.Unreachable.Add(s);

        var e = await Assert.ThrowsAsync<ProviderUnavailableException>(() => Run(SyncMode.Backfill));

        Assert.Equal(SyncEngine.MaxUnanswered, _provider.Calls.Count);
        Assert.Contains("timeout", e.Message);
    }

    [Fact]
    public async Task Symbols_yahoo_does_not_know_do_not_stop_the_run()
    {
        string[] gone = ["A.L", "B.L", "C.L", "D.L", "E.L", "F.L", "G.L"];
        Universe([.. gone, "BARC.L"]);
        foreach (var s in gone) _provider.Failing.Add(s);
        _provider.Bars["BARC.L"] = FakeProvider.Weekdays(new DateOnly(2026, 1, 1), Fri, _ => 500m);

        var report = await Run(SyncMode.Backfill);

        Assert.Equal((7, 1), (report.Failed, report.Added));
    }

    [Fact]
    public async Task Symbol_yahoo_has_not_known_for_five_sessions_is_no_longer_updated()
    {
        Universe("GONE.L", "BARC.L");
        _provider.Failing.Add("GONE.L");
        _provider.Bars["BARC.L"] = FakeProvider.Weekdays(new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 8), _ => 500m);

        foreach (var day in new[] { Mon, Tue, Wed, Thu })
        {
            At(day, 18);
            Assert.Equal(1, (await Run()).Failed);
            Assert.Equal(1, (await Run()).Failed);   // a second run in the same session is not another miss
        }
        At(Fri, 18);
        var fifth = await Run();
        At(new DateOnly(2026, 12, 7), 18);
        var calls = _provider.Calls.Count;
        var after = await Run();

        Assert.Equal(0, fifth.Failed);
        Assert.False(_store.GetInstruments().Single(i => i.Symbol == "GONE.L").Active);
        Assert.Equal(0, after.Failed);
        Assert.DoesNotContain(_provider.Calls.Skip(calls), c => c.Symbol == "GONE.L");
    }

    [Fact]
    public async Task Recent_day_that_yahoo_corrects_slightly_is_updated_on_the_next_run()
    {
        Universe("BARC.L");
        _provider.Bars["BARC.L"] = FakeProvider.Weekdays(new DateOnly(2026, 1, 1), Thu, _ => 500m);
        At(Thu, 18);
        await Run(SyncMode.Backfill);

        // Thursday's high after the closing auction, and Friday
        _provider.Bars["BARC.L"] = FakeProvider.Weekdays(new DateOnly(2026, 1, 1), Fri, _ => 500m)
            .Select(b => b.Date == Thu ? b with { High = 507m } : b).ToList();
        At(Fri, 18);
        await Run();

        Assert.Equal(507m, _store.GetDailyBars("BARC.L", Thu, Thu).Single().High);
        Assert.Equal(507m, _classic.Calls[^1].History.Single(b => b.Date == Thu).High);
    }

    [Fact]
    public async Task Zero_or_negative_price_rejected()
    {
        Universe("BARC.L");
        Seed("BARC.L", new DateOnly(2026, 10, 1), Tue);
        _provider.Bars["BARC.L"] = FakeProvider.Weekdays(new DateOnly(2026, 10, 1), Tue, _ => 500m);
        _provider.Bars["BARC.L"].Add(new DailyBar(Wed, 500m, 505m, 0m, 501m, 10));
        _provider.Bars["BARC.L"].Add(new DailyBar(Thu, -1m, 505m, 495m, 501m, 10));
        _provider.Bars["BARC.L"].Add(FakeProvider.Bar(Fri, 502m));

        await Run();

        Assert.Equal(new[] { Fri }, _store.GetDailyBars("BARC.L", Wed).Select(b => b.Date));
    }

    [Fact]
    public async Task Classic_write_that_failed_is_retried_on_the_next_run()
    {
        Universe("BARC.L");
        _provider.Bars["BARC.L"] = FakeProvider.Weekdays(new DateOnly(2026, 1, 1), Fri, _ => 500m);
        _classic.FailNext = 1;

        var first = await Run(SyncMode.Backfill);
        var second = await Run();

        Assert.Equal(1, first.Failed);
        Assert.Contains(first.Errors, e => e.Contains("BARC.L") && e.Contains("locked"));
        Assert.Equal(0, second.Failed);
        Assert.Single(_classic.Calls);
        Assert.Single(_provider.Calls);   // the store was already up to date
    }

    [Fact]
    public async Task Deferred_classic_write_is_not_a_failure_and_is_written_next_run()
    {
        Universe("BARC.L", "RR.L");
        _provider.Bars["BARC.L"] = FakeProvider.Weekdays(new DateOnly(2026, 1, 1), Fri, _ => 500m);
        _provider.Bars["RR.L"] = FakeProvider.Weekdays(new DateOnly(2026, 1, 1), Fri, _ => 900m);
        _classic.DeferNext = 2;

        var first = await Run(SyncMode.Backfill);
        Assert.Equal((0, 2, 2), (first.Failed, first.Deferred, first.Added));
        Assert.Empty(first.Errors);
        Assert.Empty(_classic.Calls);

        var second = await Run();
        Assert.Equal((0, 0), (second.Failed, second.Deferred));
        Assert.Equal(2, _classic.Calls.Count);
        Assert.Equal(2, _provider.Calls.Count);   // no second fetch
    }

    [Fact]
    public async Task Classic_tables_get_bad_prints_trimmed_but_the_store_keeps_yahoos_prices()
    {
        Universe("BARC.L");
        var spike = new DateOnly(2026, 3, 23);
        _provider.Bars["BARC.L"] = FakeProvider.Weekdays(new DateOnly(2026, 1, 1), Fri, _ => 500m)
            .Select(b => b.Date == spike ? b with { High = 600m } : b).ToList();

        await Run(SyncMode.Backfill);

        Assert.Equal(600m, _store.GetDailyBars("BARC.L", spike, spike).Single().High);
        Assert.Equal(500m, _classic.Calls.Single().History.Single(b => b.Date == spike).High);
    }

    [Fact]
    public async Task Without_a_classic_sink_only_the_store_is_updated()
    {
        Universe("BARC.L");
        _provider.Bars["BARC.L"] = FakeProvider.Weekdays(new DateOnly(2026, 1, 1), Fri, _ => 500m);

        var report = await new SyncEngine(_provider, _store, _ => Task.FromResult<IReadOnlyList<UniverseEntry>>(_universe),
            _mapping, null, _clock, NullLogger.Instance).RunAsync(SyncMode.Backfill, CancellationToken.None);

        Assert.Equal(1, report.Added);
        Assert.Equal(Fri, _store.GetLastDailyDate("BARC.L"));
    }

    [Fact]
    public async Task Classic_rewrite_after_a_resync_is_retried_if_it_fails()
    {
        Universe("BARC.L");
        Seed("BARC.L", new DateOnly(2026, 10, 1), Thu);
        _provider.Bars["BARC.L"] = FakeProvider.Weekdays(new DateOnly(2026, 10, 1), Fri, _ => 250m);
        _provider.Splits["BARC.L"] = [new SplitEvent(Fri, 2, 1)];
        _classic.FailNext = 1;

        var first = await Run();
        var second = await Run();

        Assert.Equal((1, 1), (first.Resynced, first.Failed));
        Assert.Equal((0, 0), (second.Resynced, second.Failed));
        Assert.All(Assert.Single(_classic.Calls).History, b => Assert.Equal(250m, b.Close));
    }
}
