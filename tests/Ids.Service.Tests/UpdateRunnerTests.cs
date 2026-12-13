using Ids.Core.Mapping;
using Ids.Core.Model;
using Ids.Core.Providers;
using Ids.Core.Store;
using Ids.Core.Sync;
using Ids.Core.Universe;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace Ids.Service.Tests;

public sealed class UpdateRunnerTests : IDisposable
{
    private static readonly DateOnly Fri = new(2026, 12, 4);
    private readonly TempDir _dir = new();
    private readonly PriceStore _store;
    private readonly DailyProvider _yahoo = new();
    private readonly FakeClassic _classic = new();
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 4, 17, 30, 0, TimeSpan.Zero));
    private List<UniverseEntry> _universe = [new("BARC.L", "Barclays", "Stock", "FTSE100"), new("RR.L", "Rolls-Royce", "Stock", "FTSE100")];
    private Exception? _universeError;

    public UpdateRunnerTests() => _store = new PriceStore(Path.Combine(_dir.Path, "prices.db"));

    public void Dispose()
    {
        _store.Dispose();
        _dir.Dispose();
    }

    private UpdateRunner Runner(IClassicOpener? classic = null) => new(_store, _yahoo,
        _ => _universeError is null ? Task.FromResult<IReadOnlyList<UniverseEntry>>(_universe) : throw _universeError,
        new Dictionary<string, MappingEntry>(), classic ?? _classic, _clock, NullLogger.Instance);

    [Fact]
    public async Task First_run_backfills_writes_the_classic_tables_and_records_the_session()
    {
        var runner = Runner();
        Assert.Null(runner.LastSession);
        var run = await runner.RunAsync(default);

        Assert.Null(run.Problem);
        Assert.Equal((2, 0, false), (run.Added, run.Failed, run.ClassicPending));
        Assert.Equal(Fri, runner.LastSession);
        Assert.Equal(["BARC.L", "RR.L"], _classic.Sink.Written);
        Assert.True(_classic.Disposed);
    }

    [Fact]
    public async Task Finish_runs_after_the_sync_when_the_classic_tables_are_open()
    {
        _classic.Sink.AfterWrite = () => Assert.Equal(0, _classic.Sink.Finished);   // after every instrument
        await Runner().RunAsync(default);
        Assert.Equal(1, _classic.Sink.Finished);
    }

    [Fact]
    public async Task Finish_is_skipped_while_ids_charting_is_open()
    {
        _classic.Sink.AfterWrite = () => _classic.Running = true;   // opened during the run
        await Runner().RunAsync(default);
        Assert.Equal(0, _classic.Sink.Finished);
    }

    [Fact]
    public async Task A_failing_finish_is_logged_and_the_run_still_counts()
    {
        _classic.Sink.FinishError = new IOException("Analysis.DB is locked");
        var runner = Runner();
        var run = await runner.RunAsync(default);
        Assert.Null(run.Problem);
        Assert.Equal(2, run.Added);
        Assert.Equal(Fri, runner.LastSession);
        Assert.True(_classic.Disposed);
    }

    [Fact]
    public async Task Runs_in_the_same_session_are_counted_as_attempts()
    {
        _yahoo.FailSymbol = "RR.L";
        var first = await Runner().RunAsync(default);
        var second = await Runner().RunAsync(default);
        _clock.Advance(TimeSpan.FromDays(3));   // Monday 17:30
        var monday = await Runner().RunAsync(default);

        Assert.Equal((1, 2, 1), (first.Attempt, second.Attempt, monday.Attempt));
        Assert.Equal(1, monday.Failed);
    }

    [Fact]
    public async Task Open_classic_program_keeps_the_classic_writes_for_later()
    {
        _classic.Running = true;
        var run = await Runner().RunAsync(default);
        Assert.True(run.ClassicPending);
        Assert.Equal(0, _classic.Opened);
        Assert.Equal(Fri, _store.GetLastDailyDate("BARC.L"));

        _classic.Running = false;
        var later = await Runner().RunAsync(default);
        Assert.False(later.ClassicPending);
        Assert.Equal(["BARC.L", "RR.L"], _classic.Sink.Written);
        Assert.Equal(2, _yahoo.Calls);   // prices were not fetched again
    }

    [Fact]
    public async Task Program_opened_during_the_run_defers_the_rest()
    {
        _classic.Sink.AfterWrite = () => _classic.Running = true;
        var run = await Runner().RunAsync(default);
        Assert.Equal(["BARC.L"], _classic.Sink.Written);
        Assert.Equal((0, 1, true), (run.Failed, run.Deferred, run.ClassicPending));
    }

    [Fact]
    public async Task Folder_that_is_not_original_data_is_a_problem_but_prices_are_stored()
    {
        _classic.Problems = ["LO,0001 Barclays: updated 2005-01-07 after the original data ends"];
        var runner = Runner();
        var run = await runner.RunAsync(default);
        Assert.Contains("not the original IDS data", run.Problem);
        Assert.Contains("LO,0001", run.Problem);
        Assert.Equal(Fri, runner.LastSession);
        Assert.Empty(_classic.Sink.Written);
    }

    [Fact]
    public async Task Classic_tables_that_cannot_be_opened_are_a_problem_but_prices_are_stored()
    {
        _classic.OpenError = new DllNotFoundException("IDAPI32.DLL");
        var run = await Runner().RunAsync(default);
        Assert.Contains("IDAPI32.DLL", run.Problem);
        Assert.Equal(Fri, _store.GetLastDailyDate("RR.L"));
    }

    [Fact]
    public async Task Universe_failure_is_a_failed_run_and_the_session_is_not_recorded()
    {
        _universeError = new HttpRequestException("No such host is known");
        var runner = Runner();
        var run = await runner.RunAsync(default);
        Assert.Contains("No such host is known", run.Problem);
        Assert.Null(runner.LastSession);
    }

    [Fact]
    public async Task Every_instrument_failing_is_a_failed_run()
    {
        _yahoo.Fail = true;
        var runner = Runner();
        var run = await runner.RunAsync(default);
        Assert.Contains("no instrument could be updated", run.Problem);
        Assert.Null(runner.LastSession);
    }

    [Fact]
    public async Task One_instrument_failing_is_not_a_failed_run()
    {
        _yahoo.FailSymbol = "RR.L";
        var runner = Runner();
        var run = await runner.RunAsync(default);
        Assert.Null(run.Problem);
        Assert.Equal(1, run.Failed);
        Assert.Equal(Fri, runner.LastSession);
    }

    [Fact]
    public async Task Last_run_is_remembered_across_restarts()
    {
        var run = await Runner().RunAsync(default);
        var again = Runner();
        Assert.Equal(run, again.LastRun);
        Assert.Equal(Fri, again.LastSession);
    }

    [Fact]
    public async Task Without_a_classic_folder_only_the_store_is_updated()
    {
        var runner = new UpdateRunner(_store, _yahoo, _ => Task.FromResult<IReadOnlyList<UniverseEntry>>(_universe),
            new Dictionary<string, MappingEntry>(), null, _clock, NullLogger.Instance);
        var run = await runner.RunAsync(default);
        Assert.Null(run.Problem);
        Assert.Equal(2, run.Added);
    }

    private sealed class DailyProvider : IPriceProvider
    {
        public int Calls;
        public bool Fail;
        public string? FailSymbol;

        public Task<DailyHistory> GetDailyAsync(string symbol, DateOnly from, DateOnly to, CancellationToken ct)
        {
            Calls++;
            if (Fail || symbol == FailSymbol) throw new ProviderException(symbol, "HTTP 500");
            var bars = new List<DailyBar>();
            for (var d = from; d <= to; d = d.AddDays(1))
                if (d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday)) bars.Add(new DailyBar(d, 100m, 101m, 99m, 100m, 1000));
            return Task.FromResult(new DailyHistory(symbol, "GBp", bars, []));
        }

        public Task<IReadOnlyList<IntradayBar>> GetIntraday15mAsync(string symbol, CancellationToken ct) => throw new NotSupportedException();
        public Task<Quote> GetQuoteAsync(string symbol, CancellationToken ct) => throw new NotSupportedException();
    }

    private sealed class FakeClassic : IClassicOpener
    {
        public bool Running;
        public int Opened;
        public bool Disposed;
        public IReadOnlyList<string> Problems = [];
        public Exception? OpenError;
        public RecordingSink Sink { get; } = new();

        public bool IsProgramRunning() => Running;

        public ClassicConnection Open(PriceStore store, IReadOnlyDictionary<string, MappingEntry> mapping, ILogger log)
        {
            if (OpenError is not null) throw OpenError;
            Opened++;
            return new ClassicConnection(Problems.Count == 0 ? Sink : null, Problems, new Disposer(() => Disposed = true));
        }
    }

    private sealed class RecordingSink : IClassicSink
    {
        public List<string> Written { get; } = new();
        public Action? AfterWrite;
        public int Finished;
        public Exception? FinishError;

        public void Finish()
        {
            if (FinishError is not null) throw FinishError;
            Finished++;
        }

        public void Apply(Instrument instrument, IReadOnlyList<DailyBar> fullHistory)
        {
            Written.Add(instrument.Symbol);
            AfterWrite?.Invoke();
        }
    }

    private sealed class Disposer(Action a) : IDisposable
    {
        public void Dispose() => a();
    }
}
