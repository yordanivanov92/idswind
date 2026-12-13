using Ids.Classic.Db;
using Ids.Core.Model;

namespace Ids.Web;

/// <param name="StorePath">The price store (prices.db) of IDS Price Service; read only.</param>
/// <param name="IdsFolder">IDS Charting's folder (C:\IDSWin): its history before the store, and the saved analyses.</param>
/// <param name="Port">On 127.0.0.1; 0 picks a free port (tests).</param>
/// <param name="LiveQuote">Today's quote for a symbol (the tray app's live-quote cache); null = no live bar.</param>
/// <param name="Classic">IDS Charting's tables given directly (tests); otherwise read from <paramref name="IdsFolder"/>.</param>
/// <param name="DrawingsPath">The app's own drawings; by default drawings.db next to the store.</param>
/// <param name="Log">Where problems are written (the tray app's log); none by default.</param>
/// <param name="InstanceId">Answered at /api/instance, so the IDS Charts shortcut can tell its own user's charts from
/// another Windows user's on the same PC.</param>
public sealed record WebOptions(
    string StorePath,
    string? IdsFolder = null,
    int Port = WebOptions.DefaultPort,
    Func<string, CancellationToken, Task<Quote?>>? LiveQuote = null,
    IClassicDatabase? Classic = null,
    string? DrawingsPath = null,
    Microsoft.Extensions.Logging.ILogger? Log = null,
    string? InstanceId = null)
{
    public const int DefaultPort = 18732;
}
