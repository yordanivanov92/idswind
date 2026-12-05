using System.Globalization;

namespace Ids.Service;

/// <param name="Run">Returns a short detail on success; throws on failure.</param>
public sealed record SelfCheck(string Name, Func<CancellationToken, Task<string>> Run);

/// <summary>"Self-test": runs every check (each with a time limit) and reports one line per check.</summary>
public static class SelfTest
{
    public static async Task<IReadOnlyList<string>> RunAsync(IReadOnlyList<SelfCheck> checks, TimeSpan perCheck)
    {
        var lines = new List<string>();
        foreach (var c in checks)
        {
            using var cts = new CancellationTokenSource(perCheck);
            try
            {
                var detail = await Task.Run(() => c.Run(cts.Token), cts.Token).WaitAsync(cts.Token);
                lines.Add($"OK    {c.Name}: {detail}");
            }
            catch (OperationCanceledException) when (cts.IsCancellationRequested)
            {
                lines.Add($"FAIL  {c.Name}: no answer within {perCheck.TotalSeconds.ToString("0.#", CultureInfo.InvariantCulture)} s");
            }
            catch (Exception e)
            {
                lines.Add($"FAIL  {c.Name}: {e.Message}");
            }
        }
        return lines;
    }
}
