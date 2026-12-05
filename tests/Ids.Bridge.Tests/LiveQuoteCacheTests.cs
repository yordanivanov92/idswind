using Ids.Core.Model;
using Ids.Core.Providers;
using Microsoft.Extensions.Time.Testing;

namespace Ids.Bridge.Tests;

public sealed class LiveQuoteCacheTests : IDisposable
{
    private readonly TempStore _temp = new();
    private readonly FakeQuoteProvider _yahoo = new();
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 4, 12, 45, 0, TimeSpan.Zero));
    private readonly LiveQuoteCache _cache;

    public LiveQuoteCacheTests() => _cache = new LiveQuoteCache(_yahoo, _temp.Store, _clock, TimeSpan.FromMinutes(5));

    public void Dispose()
    {
        _cache.Dispose();
        _temp.Dispose();
    }

    [Fact]
    public async Task Cache_hits_within_5_minutes()
    {
        var first = await _cache.GetAsync("BARC.L", default);
        _clock.Advance(TimeSpan.FromMinutes(5) - TimeSpan.FromSeconds(1));
        var second = await _cache.GetAsync("BARC.L", default);
        Assert.Same(first, second);
        Assert.Equal(1, _yahoo.QuoteCalls);

        _clock.Advance(TimeSpan.FromSeconds(1));
        await _cache.GetAsync("BARC.L", default);
        Assert.Equal(2, _yahoo.QuoteCalls);
    }

    [Fact]
    public async Task Symbols_are_cached_separately()
    {
        Assert.Equal("BARC.L", (await _cache.GetAsync("BARC.L", default))!.Symbol);
        Assert.Equal("RR.L", (await _cache.GetAsync("RR.L", default))!.Symbol);
        Assert.Equal(2, _yahoo.QuoteCalls);
    }

    [Fact]
    public async Task Requests_that_arrive_together_share_one_fetch()
    {
        _yahoo.Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var a = _cache.GetAsync("BARC.L", default);
        var b = _cache.GetAsync("BARC.L", default);
        _yahoo.Gate.SetResult();
        Assert.Same(await a, await b);
        Assert.Equal(1, _yahoo.QuoteCalls);
    }

    [Fact]
    public async Task A_caller_that_gives_up_does_not_cancel_the_shared_fetch()
    {
        _yahoo.Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cts = new CancellationTokenSource();
        var impatient = _cache.GetAsync("BARC.L", cts.Token);
        var patient = _cache.GetAsync("BARC.L", default);
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => impatient);
        _yahoo.Gate.SetResult();
        Assert.NotNull(await patient);
    }

    [Fact]
    public async Task Failure_gives_null_and_is_retried_after_a_minute_not_every_poll()
    {
        _yahoo.Quote = s => throw new ProviderException(s, "HTTP 404");
        Assert.Null(await _cache.GetAsync("GONE.L", default));
        _clock.Advance(TimeSpan.FromSeconds(55));
        Assert.Null(await _cache.GetAsync("GONE.L", default));
        Assert.Equal(1, _yahoo.QuoteCalls);

        _clock.Advance(TimeSpan.FromSeconds(5));
        _yahoo.Quote = s => Fixtures.Ftse with { Symbol = s };
        Assert.NotNull(await _cache.GetAsync("GONE.L", default));
        Assert.Equal(2, _yahoo.QuoteCalls);
    }

    [Fact]
    public async Task Network_errors_are_failures_too()
    {
        _yahoo.Quote = _ => throw new HttpRequestException("no route");
        Assert.Null(await _cache.GetAsync("BARC.L", default));
    }

    [Fact]
    public async Task Each_fetch_also_saves_the_15_minute_bars()
    {
        var t = new DateTimeOffset(2026, 12, 4, 8, 0, 0, TimeSpan.Zero);
        _yahoo.Intraday = _ => [new IntradayBar(t, 410m, 412m, 409m, 411m), new IntradayBar(t.AddMinutes(15), 411m, 413m, 410m, 412m)];
        await _cache.GetAsync("BARC.L", default);
        await _cache.IdleAsync();
        Assert.Equal(2, _temp.Store.GetIntraday("BARC.L").Count);

        await _cache.GetAsync("BARC.L", default);
        await _cache.IdleAsync();
        Assert.Equal(1, _yahoo.IntradayCalls);
    }

    [Fact]
    public async Task Intraday_failure_does_not_lose_the_quote()
    {
        _yahoo.Intraday = s => throw new ProviderException(s, "no 15m data");
        Assert.NotNull(await _cache.GetAsync("BARC.L", default));
        await _cache.IdleAsync();
        Assert.Empty(_temp.Store.GetIntraday("BARC.L"));
    }
}
