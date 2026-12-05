using System.Globalization;
using System.Net;
using Ids.Bridge;
using Ids.Classic.Db;
using Ids.Core.Store;
using Microsoft.Extensions.Logging;

namespace IdsTool;

/// <summary>bridge (the Price Tails server) and tails-enable.</summary>
internal static class BridgeCommands
{
    public static async Task<int> Bridge(string[] args)
    {
        var o = Commands.Options(args, "verbose");
        var log = new ConsoleLogger(o.ContainsKey("verbose") ? LogLevel.Debug : LogLevel.Information);
        var port = o.GetValueOrDefault("port") is { } p ? int.Parse(p, CultureInfo.InvariantCulture) : PriceTailsServer.DefaultPort;
        TimeProvider clock = TimeProvider.System;
        if (o.GetValueOrDefault("as-of") is { } asOf)
        {
            // Bench testing: pretend it is that time (the clock still runs).
            var offset = DateTimeOffset.Parse(asOf, CultureInfo.InvariantCulture) - DateTimeOffset.UtcNow;
            clock = new ShiftedClock(offset);
            log.LogInformation("Pretending the time is {Now:u}", clock.GetUtcNow());
        }

        using var store = new PriceStore(o.GetValueOrDefault("store") ?? Commands.DefaultStore);
        var ids = o.GetValueOrDefault("ids");
        using var cache = new LiveQuoteCache(Commands.Yahoo(), store, clock, TimeSpan.FromMinutes(5), log);
        var tails = new TailQuotes(() => new SymbolResolver(store.GetInstruments(),
            ids is null ? [] : new FileClassicDatabase(ids).AllSymbols()), cache, store, clock, log);
        var server = new PriceTailsServer(tails.ForRequestAsync, IPAddress.Loopback, port, log);

        using var stop = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };
        await server.StartAsync(stop.Token);
        Console.WriteLine($"Price Tails bridge on 127.0.0.1:{server.Port}; IDS settings: host 127.0.0.1, URL :{server.Port}/cgi-bin/cod3.pl. Ctrl+C stops.");
        try { await Task.Delay(Timeout.Infinite, stop.Token); } catch (OperationCanceledException) { }
        await server.StopAsync();
        return 0;
    }

    public static int TailsEnable(string[] args)
    {
        if (!OperatingSystem.IsWindows())
        {
            Console.Error.WriteLine("tails-enable works on Windows only");
            return 2;
        }
        if (args.Contains("--list"))
        {
            foreach (var line in PriceServerSwitch.Describe()) Console.WriteLine(line);
            return 0;
        }
        int? menuId = Array.IndexOf(args, "--menu-id") is var i and >= 0 && i + 1 < args.Length
            ? int.Parse(args[i + 1], CultureInfo.InvariantCulture) : null;
        var result = PriceServerSwitch.Enable(menuId: menuId);
        Console.WriteLine(result switch
        {
            PriceServerSwitch.Result.ProgramNotRunning => "IDS Charting is not running",
            PriceServerSwitch.Result.AlreadyOn => "Enable DCOM Price Server was already ticked",
            PriceServerSwitch.Result.TurnedOn => "Ticked Enable DCOM Price Server",
            PriceServerSwitch.Result.MenuNotFound => "Could not find View > DDE Setup in IDS Charting's menu",
            PriceServerSwitch.Result.CheckboxNotFound => "Opened DDE Setup, but found no Enable DCOM Price Server box",
            _ => "Tried to tick Enable DCOM Price Server, but it stayed unticked",
        });
        return result is PriceServerSwitch.Result.AlreadyOn or PriceServerSwitch.Result.TurnedOn ? 0 : 1;
    }

    private sealed class ShiftedClock(TimeSpan offset) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + offset;
    }
}
