using System.Buffers.Binary;
using System.Text;

namespace Ids.Classic.Paradox;

/// <summary>
/// Read-only Paradox 7 table reader (port of tools/paradox/px.py). Reads the .DB file and,
/// for BLOB/memo fields, the sibling .MB file, into memory (<see cref="ReadFields"/> reads only the header).
/// Never writes.
/// </summary>
public sealed class ParadoxTable
{
    private static readonly Dictionary<byte, char> FieldTypes = new()
    {
        [0x01] = 'A', [0x02] = 'D', [0x03] = 'S', [0x04] = 'I', [0x05] = '$', [0x06] = 'N',
        [0x09] = 'L', [0x0C] = 'M', [0x0D] = 'B', [0x0E] = 'F', [0x0F] = 'O', [0x10] = 'G',
        [0x14] = 'T', [0x15] = '@', [0x16] = '+', [0x17] = '#', [0x18] = 'Y',
    };

    private readonly byte[] _db;
    private readonly byte[]? _mb;
    private readonly Encoding _enc;
    private readonly int _recSize, _hdrSize, _blockSize, _firstBlock;

    public IReadOnlyList<(string Name, char Type, int Size)> Fields { get; }
    public int RecordCount { get; }
    public string Path { get; }

    static ParadoxTable() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    private ParadoxTable(string path)
    {
        Path = path;
        _enc = Encoding.GetEncoding(1252);
        _db = ReadShared(path);
        _recSize = BinaryPrimitives.ReadUInt16LittleEndian(_db.AsSpan(0));
        _hdrSize = BinaryPrimitives.ReadUInt16LittleEndian(_db.AsSpan(2));
        _blockSize = _db[5] * 1024;
        RecordCount = (int)BinaryPrimitives.ReadUInt32LittleEndian(_db.AsSpan(6));
        _firstBlock = BinaryPrimitives.ReadUInt16LittleEndian(_db.AsSpan(0x0E));
        Fields = ParseFields(_db, _enc);

        var mbPath = System.IO.Path.ChangeExtension(path, ".MB");
        if (!File.Exists(mbPath)) mbPath = System.IO.Path.ChangeExtension(path, ".mb");
        _mb = File.Exists(mbPath) ? ReadShared(mbPath) : null;
    }

    /// <summary>The field list from the table's header only (no records, no .MB file).</summary>
    public static IReadOnlyList<(string Name, char Type, int Size)> ReadFields(string dbPath)
    {
        using var fs = new FileStream(dbPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var size = new byte[4];
        fs.ReadExactly(size);
        var header = new byte[Math.Min(BinaryPrimitives.ReadUInt16LittleEndian(size.AsSpan(2)), (int)fs.Length)];
        fs.Position = 0;
        fs.ReadExactly(header);
        return ParseFields(header, Encoding.GetEncoding(1252));
    }

    private static List<(string, char, int)> ParseFields(byte[] db, Encoding enc)
    {
        int fileType = db[4];
        int nFields = BinaryPrimitives.ReadUInt16LittleEndian(db.AsSpan(0x21));
        int version = db[0x39];

        int off = version >= 5 && (fileType == 0 || fileType == 2) ? 0x78 : 0x58;
        var types = new (char Type, int Size)[nFields];
        for (int i = 0; i < nFields; i++)
        {
            byte t = db[off + 2 * i];
            types[i] = (FieldTypes.TryGetValue(t, out var c) ? c : '?', db[off + 2 * i + 1]);
        }
        int p = off + 2 * nFields + 4 + 4 * nFields;
        p += version >= 0x0C ? 261 : 79; // table name
        var fields = new List<(string, char, int)>(nFields);
        for (int i = 0; i < nFields; i++)
        {
            int end = Array.IndexOf(db, (byte)0, p);
            fields.Add((enc.GetString(db, p, end - p), types[i].Type, types[i].Size));
            p = end + 1;
        }
        return fields;
    }

    /// <summary>IdsWinV2 and BDE keep the tables open read/write; File.ReadAllBytes (FileShare.Read)
    /// would then fail on Windows with a sharing violation (spike S2).</summary>
    private static byte[] ReadShared(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var buf = new byte[fs.Length];
        fs.ReadExactly(buf);
        return buf;
    }

    public static ParadoxTable Open(string dbPath) => new(dbPath);

    public IEnumerable<IReadOnlyDictionary<string, object?>> Records()
    {
        int block = _firstBlock;
        var seen = new HashSet<int>();
        while (block != 0 && seen.Add(block))
        {
            int bo = _hdrSize + (block - 1) * _blockSize;
            int next = BinaryPrimitives.ReadUInt16LittleEndian(_db.AsSpan(bo));
            int addDataSize = BinaryPrimitives.ReadInt16LittleEndian(_db.AsSpan(bo + 4));
            int n = addDataSize >= 0 ? addDataSize / _recSize + 1 : 0;
            for (int i = 0; i < n; i++)
            {
                int p = bo + 6 + i * _recSize;
                var row = new Dictionary<string, object?>(Fields.Count);
                foreach (var (name, type, size) in Fields)
                {
                    row[name] = Value(type, _db.AsSpan(p, size));
                    p += size;
                }
                yield return row;
            }
            block = next;
        }
    }

    private object? Value(char type, ReadOnlySpan<byte> raw)
    {
        switch (type)
        {
            case 'A':
            {
                int end = raw.IndexOf((byte)0);
                var s = end < 0 ? raw : raw[..end];
                return s.Length == 0 ? null : _enc.GetString(s);
            }
            case 'M' or 'B' or 'F' or 'O' or 'G':
                return Blob(raw);
        }
        if (!raw.ContainsAnyExcept((byte)0)) return null;
        Span<byte> b = stackalloc byte[raw.Length];
        raw.CopyTo(b);
        switch (type)
        {
            case 'D' or 'S' or 'I' or '+' or 'T':
            {
                b[0] ^= 0x80; // stored with the sign bit flipped
                long v = b.Length switch
                {
                    2 => BinaryPrimitives.ReadInt16BigEndian(b),
                    4 => BinaryPrimitives.ReadInt32BigEndian(b),
                    _ => throw new InvalidDataException($"integer field of {b.Length} bytes"),
                };
                return type switch
                {
                    'D' => DateOnly.FromDayNumber((int)v - 1),
                    'T' => TimeSpan.FromMilliseconds(v),
                    _ => (int?)(int)v,
                };
            }
            case 'N' or '$' or '@':
            {
                if ((b[0] & 0x80) != 0) b[0] &= 0x7F;
                else for (int i = 0; i < b.Length; i++) b[i] ^= 0xFF;
                double v = BinaryPrimitives.ReadDoubleBigEndian(b);
                if (type == '@')
                    return DateTime.MinValue.AddMilliseconds(v).AddDays(-1);
                return v;
            }
            case 'L':
                return (b[0] & 0x7F) != 0;
            default:
                return raw.ToArray();
        }
    }

    private byte[]? Blob(ReadOnlySpan<byte> raw)
    {
        int n = raw.Length;
        uint offset = BinaryPrimitives.ReadUInt32LittleEndian(raw[(n - 10)..]);
        int length = (int)BinaryPrimitives.ReadUInt32LittleEndian(raw[(n - 6)..]);
        if (length == 0) return null;
        if (offset == 0 && length <= n - 10) return raw[..length].ToArray();
        if (_mb == null) throw new InvalidDataException($"{Path}: BLOB field but no .MB file");
        int index = (int)(offset & 0xFF);
        int blockOffset = (int)(offset & 0xFFFFFF00);
        if (index == 0xFF)
            return _mb.AsSpan(blockOffset + 9, length).ToArray();
        int entry = blockOffset + 12 + index * 5;
        int dataOffset = _mb[entry] * 16;
        return _mb.AsSpan(blockOffset + dataOffset, length).ToArray();
    }
}
