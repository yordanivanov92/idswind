using System.Buffers.Binary;

namespace Ids.Classic.Prices;

/// <summary>
/// IDS price blob: little-endian int32 (low, high) pairs, value = price × 10 000.
/// </summary>
public static class PriceBlob
{
    public const decimal Scale = 10000m;

    /// <summary>Decodes whole pairs; a trailing partial pair (seen as a 4-byte tail) is ignored.</summary>
    public static (int Low, int High)[] Decode(byte[] blob)
    {
        var pairs = new (int, int)[blob.Length / 8];
        for (int i = 0; i < pairs.Length; i++)
            pairs[i] = (BinaryPrimitives.ReadInt32LittleEndian(blob.AsSpan(i * 8)),
                        BinaryPrimitives.ReadInt32LittleEndian(blob.AsSpan(i * 8 + 4)));
        return pairs;
    }

    public static byte[] Encode(IReadOnlyList<(int Low, int High)> pairs)
    {
        var b = new byte[pairs.Count * 8];
        for (int i = 0; i < pairs.Count; i++)
        {
            BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(i * 8), pairs[i].Low);
            BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(i * 8 + 4), pairs[i].High);
        }
        return b;
    }

    public static int ToRaw(decimal price) =>
        checked((int)Math.Round(price * Scale, MidpointRounding.AwayFromZero));

    public static decimal FromRaw(int raw) => raw / Scale;
}
