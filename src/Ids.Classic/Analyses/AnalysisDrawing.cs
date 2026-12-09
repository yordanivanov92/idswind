namespace Ids.Classic.Analyses;

/// <summary>A saved IDS analysis, decoded (spike S5). Prices are as stored; dates are Delphi dates converted.</summary>
/// <param name="Period">The header's period byte (1 = daily in every analysis checked).</param>
/// <param name="ReferencePrice">The price of the view's reference marker.</param>
public sealed record AnalysisDrawing(int Period, double ReferencePrice, DateOnly DisplayUpto,
    IReadOnlyList<AnchorDrawing> Anchors, IReadOnlyList<NoteDrawing> Notes);

/// <summary>An anchor point (a pivot) and what was drawn from it.</summary>
public sealed record AnchorDrawing(DateOnly Date, double Price, IReadOnlyList<AngleDrawing> Angles,
    IReadOnlyList<PercentDrawing> Percents, IReadOnlyList<RetraceDrawing> Retraces, IReadOnlyList<CycleDrawing> Cycles);

/// <summary>A Gann angle: <see cref="Points"/> of price per <see cref="Periods"/> time units (IDS's label
/// "{Points}x{Periods}"); <see cref="Unit"/> as stored (3 is labelled "Monthly"). Until: where the line stops, if set.</summary>
public sealed record AngleDrawing(int Periods, int Points, int Unit, DateOnly? Until);

/// <summary>A percentage line drawn from the anchor.</summary>
public sealed record PercentDrawing(double Percent, DateOnly? Until);

/// <summary>A retracement at <see cref="Ratio"/> between two prices.</summary>
public sealed record RetraceDrawing(double Ratio, double From, double To);

/// <summary>A time cycle: <see cref="Value"/> with the stored unit byte.</summary>
public sealed record CycleDrawing(int Value, int Unit);

/// <summary>A text note placed at a date and price.</summary>
public sealed record NoteDrawing(DateOnly Date, double Price, IReadOnlyList<string> Lines);
