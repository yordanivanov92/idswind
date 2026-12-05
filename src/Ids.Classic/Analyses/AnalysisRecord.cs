namespace Ids.Classic.Analyses;

/// <summary>
/// Where the price store remembers which saved analyses it rescaled (fix B): per window number, the ratio and a
/// hash of the stream it wrote. An analysis whose stream still has that hash, for that ratio, is never rescaled
/// again (a run interrupted between the analyses and the prices); an original stream put back by "start again"
/// has another hash and is rescaled again.
/// </summary>
public sealed record AnalysisRecord(Func<int, string?> Get, Action<int, string> Set)
{
    public static string Key(int windowNo) => "classic.analysis." + windowNo;

    public static string Value(decimal ratio, byte[] stream) => $"{ratio.ToString("0.########", System.Globalization.CultureInfo.InvariantCulture)}|{Hash(stream)}";

    public static string Hash(byte[] stream) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream))[..16];
}
