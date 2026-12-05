using System.IO.Compression;
using Ids.Core.Model;
using Ids.Core.Store;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

namespace Ids.Service.Tests;

public sealed class FileLoggerTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 4, 17, 30, 5, TimeSpan.Zero));

    public void Dispose() => _dir.Dispose();

    [Fact]
    public void Lines_go_to_one_file_per_day_with_level_and_exception()
    {
        using var provider = new FileLoggerProvider(_dir.Path, _clock);
        var log = provider.CreateLogger("x");
        log.LogInformation("Sync of {Count} instruments", 352);
        log.LogError(new IOException("table is locked"), "BARC.L: classic update failed");
        _clock.Advance(TimeSpan.FromDays(1));
        log.LogWarning("next day");

        var files = Directory.GetFiles(_dir.Path).Select(Path.GetFileName).Order().ToList();
        Assert.Equal(["ids-price-service-20261204.log", "ids-price-service-20261205.log"], files);
        var first = File.ReadAllLines(Path.Combine(_dir.Path, files[0]!));
        Assert.Equal("2026-12-04 17:30:05 INFO  Sync of 352 instruments", first[0]);
        Assert.StartsWith("2026-12-04 17:30:05 ERROR BARC.L: classic update failed", first[1]);
        Assert.Contains("IOException: table is locked", string.Join("\n", first));
    }

    [Fact]
    public void Debug_lines_are_left_out()
    {
        using var provider = new FileLoggerProvider(_dir.Path, _clock);
        provider.CreateLogger("x").LogDebug("noise");
        Assert.Empty(Directory.GetFiles(_dir.Path));
    }

    [Fact]
    public void Only_the_newest_files_are_kept()
    {
        for (var d = new DateOnly(2026, 10, 1); d < new DateOnly(2026, 11, 5); d = d.AddDays(1))
            File.WriteAllText(Path.Combine(_dir.Path, $"ids-price-service-{d:yyyyMMdd}.log"), "old");
        using var provider = new FileLoggerProvider(_dir.Path, _clock, keep: 30);
        provider.CreateLogger("x").LogInformation("today");
        var files = Directory.GetFiles(_dir.Path).Select(Path.GetFileName).Order().ToList();
        Assert.Equal(30, files.Count);
        Assert.Equal("ids-price-service-20261204.log", files[^1]);
    }
}

public sealed class LogExportTests : IDisposable
{
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    [Fact]
    public void Zip_holds_the_logs_and_a_summary_of_the_store()
    {
        var paths = new ServicePaths(Path.Combine(_dir.Path, "app"));
        Directory.CreateDirectory(paths.Logs);
        File.WriteAllText(Path.Combine(paths.Logs, "ids-price-service-20261204.log"), "line");
        using (var store = new PriceStore(paths.Store))
        {
            store.UpsertInstrument(new Instrument("BARC.L", "Barclays", "Stock", "GBp", "LO,0001", new DateOnly(2003, 9, 1), true));
            store.UpsertDailyBars("BARC.L", [new DailyBar(new DateOnly(2026, 12, 4), 410m, 416m, 409m, 415m, 100)]);
            store.AddHeldDay("BARC.L", new DateOnly(2026, 11, 20), "move of 60%");
            store.SetMeta("service.last_session", "2026-12-04");

            var zip = LogExport.Create(paths, store, _dir.Path, new DateTimeOffset(2026, 12, 4, 18, 0, 0, TimeSpan.Zero));

            Assert.Equal(Path.Combine(_dir.Path, "ids-price-service-logs-20261204-1800.zip"), zip);
            using var archive = ZipFile.OpenRead(zip);
            Assert.Contains(archive.Entries, e => e.FullName == "logs/ids-price-service-20261204.log");
            using var reader = new StreamReader(archive.GetEntry("store-summary.txt")!.Open());
            var summary = reader.ReadToEnd();
            Assert.Contains("BARC.L\tLO,0001\tBarclays\t2026-12-04", summary);
            Assert.Contains("2026-11-20 move of 60%", summary);
            Assert.Contains("service.last_session = 2026-12-04", summary);
        }
    }
}

public sealed class LogExportTableSizesTests : IDisposable
{
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    [Fact]
    public void Summary_lists_the_size_of_each_ids_table_file()
    {
        // LO_DATA.MB grows with every write until BDE reuses its free space: the sizes show it on the PC
        var paths = new ServicePaths(Path.Combine(_dir.Path, "app"));
        var ids = Path.Combine(_dir.Path, "IDSWin");
        Directory.CreateDirectory(Path.Combine(ids, "Shared"));
        Directory.CreateDirectory(Path.Combine(ids, "Private.V20"));
        File.WriteAllBytes(Path.Combine(ids, "Shared", "LO_DATA.MB"), new byte[4096]);
        File.WriteAllBytes(Path.Combine(ids, "Private.V20", "symbols.DB"), new byte[2048]);
        File.WriteAllBytes(Path.Combine(ids, "Shared", "PDOXUSRS.LCK"), new byte[10]);
        using var store = new PriceStore(paths.Store);

        var zip = LogExport.Create(paths, store, _dir.Path, new DateTimeOffset(2026, 12, 4, 18, 0, 0, TimeSpan.Zero), ids);

        using var archive = ZipFile.OpenRead(zip);
        using var reader = new StreamReader(archive.GetEntry("store-summary.txt")!.Open());
        var summary = reader.ReadToEnd();
        Assert.Contains($"{Path.Combine("Shared", "LO_DATA.MB")}\t4,096", summary);
        Assert.Contains($"{Path.Combine("Private.V20", "symbols.DB")}\t2,048", summary);
        Assert.DoesNotContain("PDOXUSRS", summary);
    }
}

public class SelfTestTests
{
    [Fact]
    public async Task Every_check_runs_and_failures_are_reported()
    {
        var lines = await SelfTest.RunAsync([
            new("Price store", _ => Task.FromResult("352 instruments")),
            new("Yahoo", _ => throw new HttpRequestException("No such host is known")),
            new("Slow", async ct => { await Task.Delay(TimeSpan.FromSeconds(30), ct); return "never"; }),
            new("Price Tails port", _ => Task.FromResult("listening on 18731")),
        ], TimeSpan.FromMilliseconds(200));

        Assert.Equal([
            "OK    Price store: 352 instruments",
            "FAIL  Yahoo: No such host is known",
            "FAIL  Slow: no answer within 0.2 s",
            "OK    Price Tails port: listening on 18731",
        ], lines);
    }
}

public sealed class ServiceSettingsTests : IDisposable
{
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    [Fact]
    public void Defaults_when_there_is_no_settings_file()
    {
        var s = ServiceSettings.Load(Path.Combine(_dir.Path, "settings.json"));
        Assert.Equal(@"C:\IDSWin", s.IdsFolder);
        Assert.Equal(18731, s.Port);
    }

    [Fact]
    public void Values_in_the_file_win_and_missing_ones_keep_their_defaults()
    {
        var path = Path.Combine(_dir.Path, "settings.json");
        File.WriteAllText(path, """{ "Port": 18800 }""");
        var s = ServiceSettings.Load(path);
        Assert.Equal(18800, s.Port);
        Assert.Equal(@"C:\IDSWin", s.IdsFolder);
    }

    [Fact]
    public void Broken_file_gives_defaults_and_says_why()
    {
        var path = Path.Combine(_dir.Path, "settings.json");
        File.WriteAllText(path, "{ not json");
        var s = ServiceSettings.Load(path);
        Assert.Equal(18731, s.Port);
        Assert.NotNull(s.LoadError);
    }
}
