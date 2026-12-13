using System.Buffers.Binary;

namespace Ids.Classic.Analyses;

/// <summary>
/// A folder entry (spike S4): a saved analysis with no drawings, which opens an instrument's daily chart from the
/// Analysed tree. The same 57-byte shape as the empty entries IDS Charting itself saves: the S5 header, then an
/// empty object list.
/// </summary>
public static class FolderEntryStream
{
    public const int Length = 57;
    private static readonly byte[] Head = [0x2c, 0x01, 0x01, 0x2c, 0x01, 0x00, 0x00];   // version 300, daily, 300
    private static readonly byte[] NoObjects = [0xc8, 0, 0, 0, 0, 0, 4, 0, 0];          // c8 00, count 0, 0, 4, end

    /// <summary>The right edge of the view: this many days after <c>upto</c>, room for the angles to run on.</summary>
    public const int RightEdgeDays = 30;

    /// <param name="idsKey">The instrument's IDS key, e.g. "LO,2702" (7 characters).</param>
    /// <param name="upto">The chart's Display Upto date.</param>
    /// <param name="price">The price the view is centred on (the last close).</param>
    /// <param name="scale">The vertical scale: price per grid line.</param>
    public static byte[] Build(string idsKey, DateOnly upto, double price, double scale)
    {
        if (idsKey.Length != 7) throw new ArgumentException($"an IDS key has 7 characters: '{idsKey}'", nameof(idsKey));
        var s = new byte[Length];
        Head.CopyTo(s, 0);
        BinaryPrimitives.WriteDoubleLittleEndian(s.AsSpan(7), ToDelphi(upto));
        BinaryPrimitives.WriteDoubleLittleEndian(s.AsSpan(15), scale);
        s[23] = 1;
        BinaryPrimitives.WriteDoubleLittleEndian(s.AsSpan(24), price);
        BinaryPrimitives.WriteDoubleLittleEndian(s.AsSpan(32), ToDelphi(upto.AddDays(RightEdgeDays)));
        s[40] = 7;
        System.Text.Encoding.ASCII.GetBytes(idsKey, s.AsSpan(41));
        NoObjects.CopyTo(s, 48);
        return s;
    }

    /// <summary>True for a header-only stream: one with nothing drawn on it.</summary>
    public static bool IsEntry(byte[] stream) =>
        stream.Length == Length && stream[0] == 0x2c && stream[1] == 0x01 && stream.AsSpan(48).SequenceEqual(NoObjects);

    private static double ToDelphi(DateOnly d) => d.DayNumber - new DateOnly(1899, 12, 30).DayNumber;
}
