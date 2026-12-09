namespace Ids.Classic.Db;

/// <summary>A row of Shared\History.DB (one per instrument). Day/Week/Month blobs are the 30-slot windows.</summary>
public sealed record ClassicHistoryRow(
    string Market, double Slot, string Title, string? KnightQuote, double Factor, string BidPrices,
    DateOnly Started, DateOnly Updated, double HighestPrice, double LowestPrice, DateOnly HighestDate, DateOnly LowestDate,
    string Active, string Lows, string Highs, string Closes, string Opens, string Volumes,
    DateOnly DailyFrom, DateOnly DailyUpto, byte[] Days,
    DateOnly WeeklyFrom, DateOnly WeeklyUpto, byte[] Weeks,
    DateOnly MonthlyFrom, DateOnly MonthlyUpto, byte[] Months);

/// <summary>A row of Shared\&lt;CC&gt;_DATA.DB: the main price blocks.</summary>
public sealed record ClassicDataRow(string Market, byte[] Days, byte[] Weeks, byte[] Months);

/// <summary>A row of Shared\Category.DB (codes named in CATNAMES.DB).</summary>
public sealed record ClassicCategoryRow(string Market, short Category, short Area, short Type, short SubGroup,
    short LifeCompany, short Country, short Currency);

/// <summary>A row of Private.V20\symbols.DB.</summary>
public sealed record ClassicSymbolRow(string IdsKey, string? BridgeSymbol, string ReutersSymbol, short? Multiplier);

/// <summary>A row of Private.V20\Analysis.DB: one saved analysis (the "Analysed" tree). Key: Window No. + Folder Key.</summary>
public sealed record ClassicAnalysisRow(int WindowNo, short FolderKey, string IdsKey, DateTime? Modified, byte[] Stream,
    string? Description = null, string? Title = null);
