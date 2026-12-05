using Ids.Classic.Db;
using Ids.Core.Model;
using Microsoft.Extensions.Time.Testing;

namespace Ids.Bridge.Tests;

public class SymbolResolverTests
{
    private static readonly Instrument Ftse = new("^FTSE", "FTSE 100", "Index", "GBp", "MS,0002", null, true);
    private static readonly Instrument Barc = new("BARC.L", "Barclays", "Stock", "GBp", "LO,0001", null, true);
    private static readonly Instrument Gone = new("OLD.L", "Delisted", "Stock", "GBp", "LO,0100", null, false);

    private static SymbolResolver Resolver(params ClassicSymbolRow[] rows) => new([Ftse, Barc, Gone], rows);

    [Fact]
    public void Yahoo_symbol_of_a_store_instrument_resolves_in_any_case() =>
        Assert.Equal("BARC.L", Resolver().Resolve("barc.l"));

    [Fact]
    public void Reuters_symbol_resolves_through_symbols_DB_and_the_IDS_key() =>
        Assert.Equal("^FTSE", Resolver(new ClassicSymbolRow("MS,0002", null, ".FTSE", null)).Resolve(".FTSE"));

    [Theory]
    [InlineData("NOPE.L")]
    [InlineData("")]
    [InlineData("  ")]
    public void Unknown_symbols_resolve_to_nothing(string requested) =>
        Assert.Null(Resolver(new ClassicSymbolRow("LO,0555", null, "NOPE.L", null)).Resolve(requested));

    [Fact]
    public void Instruments_no_longer_followed_get_no_tail()
    {
        Assert.Null(Resolver().Resolve("OLD.L"));
        Assert.Null(Resolver(new ClassicSymbolRow("LO,0100", null, "OLDCO", null)).Resolve("OLDCO"));
    }

    [Fact]
    public void Reuters_symbol_shared_by_two_followed_instruments_is_ambiguous() =>
        Assert.Null(Resolver(new ClassicSymbolRow("MS,0002", null, "DUP", null), new ClassicSymbolRow("LO,0001", null, "DUP", null))
            .Resolve("DUP"));
}

public sealed class TailQuotesTests : IDisposable
{
    private static readonly DateTimeOffset FridayMidday = new(2026, 12, 4, 12, 45, 0, TimeSpan.Zero);
    private readonly TempStore _temp = new();
    private readonly FakeQuoteProvider _yahoo = new();
    private readonly FakeTimeProvider _clock = new(FridayMidday);
    private readonly LiveQuoteCache _cache;
    private int _resolverLoads;
    private readonly TailQuotes _tails;

    public TailQuotesTests()
    {
        _temp.Store.UpsertInstrument(new Instrument("^FTSE", "FTSE 100", "Index", "GBp", "MS,0002", null, true));
        _cache = new LiveQuoteCache(_yahoo, _temp.Store, _clock, TimeSpan.FromMinutes(5));
        _tails = new TailQuotes(() =>
        {
            _resolverLoads++;
            return new SymbolResolver(_temp.Store.GetInstruments(), [new ClassicSymbolRow("MS,0002", null, ".FTSE", null)]);
        }, _cache, _temp.Store, _clock);
    }

    public void Dispose()
    {
        _cache.Dispose();
        _temp.Dispose();
    }

    [Fact]
    public async Task Todays_quote_is_sent_for_the_Reuters_symbol()
    {
        var q = await _tails.ForRequestAsync(".FTSE", default);
        Assert.Equal(Fixtures.Ftse, q);
    }

    [Fact]
    public async Task Last_sessions_quote_is_not_sent_once_the_day_has_changed()
    {
        // On Saturday the chart ends on Friday; a Friday tail would be drawn again as a phantom next day.
        _clock.SetUtcNow(new DateTimeOffset(2026, 12, 5, 10, 0, 0, TimeSpan.Zero));
        Assert.Null(await _tails.ForRequestAsync(".FTSE", default));
    }

    [Fact]
    public async Task Before_the_open_yesterdays_quote_is_not_sent()
    {
        var morning = new FakeTimeProvider(new DateTimeOffset(2026, 12, 4, 7, 30, 0, TimeSpan.Zero));
        using var cache = new LiveQuoteCache(_yahoo, _temp.Store, morning, TimeSpan.FromMinutes(5));
        var tails = new TailQuotes(() => new SymbolResolver(_temp.Store.GetInstruments(), []), cache, _temp.Store, morning);
        _yahoo.Quote = s => Fixtures.Ftse with { Symbol = s, Time = new DateTimeOffset(2026, 12, 3, 16, 35, 0, TimeSpan.Zero) };
        Assert.Null(await tails.ForRequestAsync("^FTSE", default));
        Assert.Equal(1, _yahoo.QuoteCalls);
    }

    [Fact]
    public async Task Missing_previous_close_comes_from_the_store()
    {
        _temp.Store.UpsertDailyBars("^FTSE", [
            new DailyBar(new(2026, 12, 2), null, 10950m, 10800m, 10900m, null),
            new DailyBar(new(2026, 12, 3), null, 11000m, 10850m, 10939.70m, null),
            new DailyBar(new(2026, 12, 4), null, 11100m, 10850m, 11050m, null),
        ]);
        _yahoo.Quote = s => Fixtures.Ftse with { Symbol = s, PreviousClose = null };
        Assert.Equal(10939.70m, (await _tails.ForRequestAsync(".FTSE", default))!.PreviousClose);
    }

    [Fact]
    public async Task Bad_print_in_todays_high_is_trimmed_like_the_daily_bars()
    {
        var days = new List<DailyBar>();
        for (var d = new DateOnly(2026, 11, 20); d < new DateOnly(2026, 12, 4); d = d.AddDays(1))
            if (d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday))
                days.Add(new DailyBar(d, 10900m, 10950m, 10850m, 10920m, null));
        _temp.Store.UpsertDailyBars("^FTSE", days);
        _yahoo.Quote = s => Fixtures.Ftse with { Symbol = s, DayHigh = 13000m };

        var q = await _tails.ForRequestAsync(".FTSE", default);

        Assert.Equal((11050m, 10850m), (q!.DayHigh, q.DayLow));   // cut back to max(open, last)
    }

    [Fact]
    public async Task Unknown_symbols_never_reach_Yahoo()
    {
        Assert.Null(await _tails.ForRequestAsync("XYZ.L", default));
        Assert.Equal(0, _yahoo.QuoteCalls);
    }

    [Fact]
    public async Task Symbol_lists_are_reread_every_ten_minutes_to_see_new_instruments()
    {
        await _tails.ForRequestAsync(".FTSE", default);
        _clock.Advance(TimeSpan.FromMinutes(9));
        await _tails.ForRequestAsync(".FTSE", default);
        Assert.Equal(1, _resolverLoads);

        _temp.Store.UpsertInstrument(new Instrument("HFD.L", "Halfords", "Stock", "GBp", "LO,2589", null, true));
        _clock.Advance(TimeSpan.FromMinutes(1));
        Assert.NotNull(await _tails.ForRequestAsync("HFD.L", default));
        Assert.Equal(2, _resolverLoads);
    }

    [Fact]
    public async Task A_symbol_list_that_cannot_be_read_gives_no_tails_and_is_tried_again()
    {
        var loads = 0;
        var tails = new TailQuotes(() => { loads++; throw new IOException("symbols.DB locked"); }, _cache, _temp.Store, _clock);
        Assert.Null(await tails.ForRequestAsync(".FTSE", default));
        _clock.Advance(TimeSpan.FromSeconds(5));
        Assert.Null(await tails.ForRequestAsync(".FTSE", default));
        Assert.Equal(2, loads);
    }
}
