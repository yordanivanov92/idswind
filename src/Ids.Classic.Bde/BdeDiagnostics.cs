namespace Ids.Classic.Bde;

public static class BdeDiagnostics
{
    /// <summary>Initialises BDE the way the service does (or with one hex interface version) and
    /// prints the result. One version per process: a failed DbiInitFn can poison later calls.</summary>
    public static int InitProbe(string? hexVersion = null)
    {
        var r = hexVersion is null
            ? BdeNative.DbiInit(IntPtr.Zero)
            : BdeNative.DbiInitFn(Convert.ToUInt16(hexVersion, 16), IntPtr.Zero);
        Console.WriteLine($"{(hexVersion is null ? "DbiInit" : $"DbiInitFn(0x{hexVersion})")} -> 0x{r:X4} {BdeNative.Describe(r)}");
        if (r == BdeNative.DBIERR_NONE) BdeNative.DbiExit();
        return r == BdeNative.DBIERR_NONE ? 0 : 1;
    }
}
