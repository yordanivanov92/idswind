using System.Buffers.Binary;
using Ids.Classic.Analyses;

namespace Ids.Classic.Tests;

/// <summary>A folder entry: a saved analysis with no drawings that opens an instrument's daily chart (spike S4).</summary>
public sealed class FolderEntryStreamTests
{
    private static readonly DateOnly Upto = new(2026, 12, 11);

    [Fact]
    public void Build_matches_the_shape_of_ids_own_empty_entries()
    {
        var s = FolderEntryStream.Build("LO,9001", Upto, 251.5, 5);
        Assert.Equal(57, s.Length);
        Assert.Equal([0x2c, 0x01, 0x01, 0x2c, 0x01, 0x00, 0x00], s[..7]);   // version 300, daily, as IDS writes it
        Assert.Equal(Upto, AnalysisStream.FromDelphi(BinaryPrimitives.ReadDoubleLittleEndian(s.AsSpan(7))));
        Assert.Equal(5.0, BinaryPrimitives.ReadDoubleLittleEndian(s.AsSpan(15)));
        Assert.Equal(251.5, BinaryPrimitives.ReadDoubleLittleEndian(s.AsSpan(24)));
        Assert.Equal(7, s[40]);
        Assert.Equal("LO,9001"u8.ToArray(), s[41..48]);
        Assert.Equal([0xc8, 0, 0, 0, 0, 0, 4, 0, 0], s[48..]);              // no objects, then the end byte

        var d = AnalysisStream.Decode(s);
        Assert.NotNull(d);
        Assert.Equal((1, 0, 0), (d!.Period, d.Anchors.Count, d.Notes.Count));
        Assert.Equal(Upto, d.DisplayUpto);
    }

    [Fact]
    public void A_built_entry_is_an_entry_and_a_drawn_analysis_is_not()
    {
        Assert.True(FolderEntryStream.IsEntry(FolderEntryStream.Build("LO,9001", Upto, 100, 2)));
        Assert.False(FolderEntryStream.IsEntry(OneAnchor()));
        Assert.False(FolderEntryStream.IsEntry([]));
    }

    [Fact]
    public void A_key_must_be_seven_characters()
    {
        Assert.Throws<ArgumentException>(() => FolderEntryStream.Build("LO,1", Upto, 100, 2));
    }

    /// <summary>One anchor with a 24x1 angle (S5 layout).</summary>
    private static byte[] OneAnchor()
    {
        var b = new List<byte>();
        void U8(int v) => b.Add((byte)v);
        void U16(int v) { U8(v); U8(v >> 8); }
        void F64(double v) => b.AddRange(BitConverter.GetBytes(v));
        U16(300); U8(1); U16(300); U16(0); F64(46000); F64(25.0); U8(1); F64(100); F64(46030);
        U8(7); b.AddRange("LO,0001"u8.ToArray());
        U16(0xc8); U16(1); U16(8); U16(8);
        U8(0xcc); U8(0); U8(0); U8(3); F64(45990); F64(100);
        U16(0xc8); U16(1); U16(4); U16(4);
        U8(0xca); U8(0); U8(1); U8(1); U8(2); F64(0); U16(0); b.AddRange(BitConverter.GetBytes(1)); b.AddRange(BitConverter.GetBytes(24)); U8(3);
        U8(0);
        U8(0);
        return b.ToArray();
    }
}
