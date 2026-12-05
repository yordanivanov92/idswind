namespace Ids.Service.Setup;

/// <summary>What the setup window tells the client at the end, and two small checks it relies on.</summary>
public static class SetupReport
{
    public const string RunRepair = "Some settings of the computer are still missing: run IDS Setup again and press Repair.";

    /// <summary>
    /// The machine part's own problems come first, as it wrote them (they say what to do, e.g. set NET DIR in BDE
    /// Administrator); the generic "press Repair" line only when something is still missing and nothing explains it.
    /// Then the user part's problems.
    /// </summary>
    public static IReadOnlyList<string> Final(IReadOnlyList<string> machine, IReadOnlyList<MachineNeed> stillNeeded, IReadOnlyList<string> user)
    {
        var report = new List<string>(machine);
        if (machine.Count == 0 && stillNeeded.Count > 0) report.Add(RunRepair);
        report.AddRange(user);
        return report;
    }

    /// <summary>
    /// True when setup runs as the account signed in to Windows. "Run as administrator" with another account's
    /// password would put every setting in that account (spec §4 anti-goal); an unknown session user is not held
    /// against it.
    /// </summary>
    public static bool SameAccount(string processUser, string? sessionUser) =>
        sessionUser is null || string.Equals(processUser, sessionUser, StringComparison.OrdinalIgnoreCase);

    /// <summary>Replaces <paramref name="dest"/> through a ".new" copy, so an interrupted copy never leaves a broken file
    /// in its place.</summary>
    public static void ReplaceFile(string source, string dest)
    {
        var temp = dest + ".new";
        try
        {
            File.Copy(source, temp, overwrite: true);
            File.Move(temp, dest, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }
}
