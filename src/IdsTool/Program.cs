using IdsTool;

try
{
    return args.FirstOrDefault() switch
    {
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
    Console.Error.WriteLine("usage: IdsTool <bde-smoke> ...");
    return 2;
}
