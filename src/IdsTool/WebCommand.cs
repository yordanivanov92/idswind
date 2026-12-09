using Microsoft.Extensions.Hosting;
using Ids.Web;

namespace IdsTool;

/// <summary>IDS Charts without the tray app: for development and the page's end-to-end test.</summary>
internal static class WebCommand
{
    public static async Task<int> Run(string[] args)
    {
        var o = Commands.Options(args);
        var store = o.GetValueOrDefault("store") ?? throw new ArgumentException("usage: IdsTool web --store <prices.db> [--ids <IDS folder>] [--port 18732]");
        var port = o.TryGetValue("port", out var p) ? int.Parse(p) : WebOptions.DefaultPort;
        await using var app = await IdsWebHost.StartAsync(new WebOptions(store, o.GetValueOrDefault("ids"), port), CancellationToken.None);
        Console.WriteLine($"IDS Charts on {app.Urls.First()} (Ctrl+C to stop)");
        await app.WaitForShutdownAsync();
        return 0;
    }
}
