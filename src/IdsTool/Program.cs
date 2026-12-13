using IdsTool;

try
{
    return args.FirstOrDefault() switch
    {
        "build-mapping" => await Commands.BuildMapping(args),
        "sync" => await Commands.Sync(args),
        "overlap" => await Commands.Overlap(args),
        "series" => Commands.Series(args),
        "rebuild-check" => RebuildCheck.Run(args),
        "analyses-check" => AnalysesCheck.Run(args),
        "folder-entry" => FolderEntryCommand.Run(args),
        "web" => await WebCommand.Run(args),
        "bridge" => await BridgeCommands.Bridge(args),
        "tails-enable" => BridgeCommands.TailsEnable(args),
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
                            [--limit SYM,SYM,...] [--ids <IDS folder> [--backups <folder>] [--allow-open]]
               IdsTool overlap <IDS folder> <yahoo symbol> <IDS key>
               IdsTool series <IDS folder> <IDS key> [--from yyyy-mm-dd] [--to yyyy-mm-dd]
               IdsTool rebuild-check <IDS folder> [--mapping config/mapping.csv] [--all]
               IdsTool analyses-check <IDS folder> [--mapping config/mapping.csv]
               IdsTool folder-entry <IDS folder> <folder name> <IDS key> [upto yyyy-mm-dd] [price] [scale]   (Windows x86: BDE)
               IdsTool web --store <prices.db> [--ids <IDS folder>] [--port 18732]
               IdsTool bridge [--store <prices.db>] [--ids <IDS folder>] [--port 18731] [--as-of <time>] [--verbose]
               IdsTool tails-enable [--list] [--menu-id <id>]
               IdsTool bde-smoke update|insert|verify ...
               IdsTool bde-init-probe [hexVersion]
        """);
    return 2;
}
