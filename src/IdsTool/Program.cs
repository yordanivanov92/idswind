using Ids.Core.Store;
using Ids.Core.Sync;
using IdsTool;
using Microsoft.Extensions.Logging;

try
{
    return args.FirstOrDefault() switch
    {
        "build-mapping" => await Commands.BuildMapping(args),
        "sync" => await Commands.Sync(args),
        "overlap" => await Commands.Overlap(args),
        "bde-smoke" => await BdeSmoke.Run(args),
        "bde-init-probe" => Ids.Classic.Bde.BdeDiagnostics.InitProbe(args.ElementAtOrDefault(1)),
        _ => Usage(),
    };
}
catch (Exception e)
{
    Console.Error.WriteLine($"error: {e}");
    return 1;
}

static int Usage()
{
    Console.Error.WriteLine("""
        usage: IdsTool build-mapping --ids <IDS folder> [--out config/mapping.csv] [--etfs <etf list>]
               IdsTool sync [--backfill] [--mapping config/mapping.csv] [--store <prices.db>] [--etfs <etf list>]
                            [--limit SYM,SYM,...]
               IdsTool overlap <IDS folder> <yahoo symbol> <IDS key>
               IdsTool bde-smoke update|insert|verify ...
               IdsTool bde-init-probe [hexVersion]
        """);
    return 2;
}

public static partial class Program
{
    /// <summary>The classic tables are written from Task 10 on; until then sync updates the store only.</summary>
    internal static IClassicSink? ClassicSink(Dictionary<string, string?> options, PriceStore store, ILogger log) => null;
}
