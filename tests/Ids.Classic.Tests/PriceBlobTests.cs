using Ids.Classic.Paradox;
using Ids.Classic.Prices;

namespace Ids.Classic.Tests;

public class PriceBlobTests
{
    [Fact]
    public void Decodes_FTSE_daily_blob()
    {
        TestData.RequireData();
        var row = TestData.Row("shared/MS_DATA.DB", "Market", "MS,0002");
        var pairs = PriceBlob.Decode((byte[])row["Days"]!);
        Assert.Equal(5404, pairs.Length);
        Assert.Equal(8525000, pairs[0].Low);
        Assert.Equal((42840000, 43150000), pairs[5403]); // 2003-09-18: 4284 / 4315
    }

    [Fact]
    public void Decode_ignores_trailing_partial_pair()
    {
        var b = new byte[] { 1, 0, 0, 0, 2, 0, 0, 0, 0, 0, 0, 0 };
        Assert.Equal(new[] { (1, 2) }, PriceBlob.Decode(b));
    }

    [Fact]
    public void Encode_decode_round_trips_every_blob_byte_for_byte()
    {
        TestData.RequireData();
        int blobs = 0;
        foreach (var file in Directory.GetFiles(TestData.Path_("shared"), "*_DATA.DB"))
        foreach (var row in ParadoxTable.Open(file).Records())
        foreach (var field in new[] { "Days", "Weeks", "Months" })
        {
            if (row[field] is not byte[] b) continue;
            var trimmed = b[..(b.Length - b.Length % 8)];
            Assert.Equal(trimmed, PriceBlob.Encode(PriceBlob.Decode(b)));
            blobs++;
        }
        Assert.True(blobs > 4000, $"only {blobs} blobs checked");
    }

    [Fact]
    public void ToRaw_rounds_to_nearest()
    {
        Assert.Equal(40913000, PriceBlob.ToRaw(4091.3m));
        Assert.Equal(4670000, PriceBlob.ToRaw(467.00004m));
        Assert.Equal(4670001, PriceBlob.ToRaw(467.00005m));
        Assert.Equal(263509, PriceBlob.ToRaw(26.3509m));
    }

    [Fact]
    public void FromRaw_divides_by_10000()
    {
        Assert.Equal(4091.3m, PriceBlob.FromRaw(40913000));
        Assert.Equal(26.3509m, PriceBlob.FromRaw(263509));
    }
}
