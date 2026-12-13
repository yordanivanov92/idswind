using System.Runtime.InteropServices;
using System.Text;
using Ids.Classic.Paradox;
using static Ids.Classic.Bde.BdeNative;

namespace Ids.Classic.Bde;

/// <summary>One Paradox table opened through BDE on its primary index, with a record buffer.</summary>
internal sealed class BdeTable : IDisposable
{
    private const int BufferSize = 32 * 1024; // larger than any record buffer BDE needs for these tables
    private static readonly Encoding Ansi;

    static BdeTable()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        Ansi = Encoding.GetEncoding(1252);
    }

    private IntPtr _cursor;
    private readonly IntPtr _rec, _key;
    private readonly Dictionary<string, (ushort No, char Type, int Size)> _fields;
    private readonly List<ushort> _openBlobs = new();
    public string Path { get; }

    public BdeTable(IntPtr db, string path)
    {
        Path = path;
        _fields = ParadoxTable.ReadFields(path)
            .Select((f, i) => (f.Name, No: (ushort)(i + 1), f.Type, f.Size))
            .ToDictionary(f => f.Name, f => (f.No, f.Type, f.Size), StringComparer.OrdinalIgnoreCase);
        Check(DbiOpenTable(db, path, "PARADOX", null, null, 0, dbiREADWRITE, dbiOPENSHARED, xltFIELD, 0,
            IntPtr.Zero, out _cursor), $"open {path}");
        _rec = Marshal.AllocHGlobal(BufferSize);
        _key = Marshal.AllocHGlobal(BufferSize);
    }

    /// <summary>Positions on the record with this primary key and write-locks it. False if there is none.</summary>
    public bool SeekForUpdate(params (string Field, object Value)[] key)
    {
        Check(DbiInitRecord(_cursor, _key), $"init key {Path}");
        foreach (var (f, v) in key) PutInto(_key, f, v);
        var r = DbiGetRecordForKey(_cursor, 0, 0, 0, _key, _rec);
        if (r is DBIERR_RECNOTFOUND or DBIERR_EOF) return false;
        Check(r, $"find {Describe(key)} in {Path}");
        Check(DbiGetRecord(_cursor, dbiWRITELOCK, _rec, IntPtr.Zero), $"lock {Describe(key)} in {Path}");
        return true;
    }

    /// <summary>Positions on the record with this primary key (no lock). False if there is none.</summary>
    public bool Seek(params (string Field, object Value)[] key)
    {
        Check(DbiInitRecord(_cursor, _key), $"init key {Path}");
        foreach (var (f, v) in key) PutInto(_key, f, v);
        var r = DbiGetRecordForKey(_cursor, 0, 0, 0, _key, _rec);
        if (r is DBIERR_RECNOTFOUND or DBIERR_EOF) return false;
        Check(r, $"find {Describe(key)} in {Path}");
        return true;
    }

    public void NewRecord() => Check(DbiInitRecord(_cursor, _rec), $"init record {Path}");

    public void Put(string field, object? value) => PutInto(_rec, field, value);

    public void PutBlob(string field, byte[] data, bool existing)
    {
        var no = _fields[field].No;
        if (!existing && data.Length == 0) return;
        Check(DbiOpenBlob(_cursor, _rec, no, dbiREADWRITE), $"open blob {field}");
        _openBlobs.Add(no);
        if (existing) Check(DbiTruncateBlob(_cursor, _rec, no, 0), $"truncate blob {field}");
        if (data.Length > 0) Check(DbiPutBlob(_cursor, _rec, no, 0, (uint)data.Length, data), $"write blob {field}");
    }

    public void Modify()
    {
        try { Check(DbiModifyRecord(_cursor, _rec, 1), $"modify record in {Path}"); }
        finally { FreeBlobs(); }
        Check(DbiSaveChanges(_cursor), $"save changes to {Path}");
    }

    public void Insert()
    {
        try { Check(DbiInsertRecord(_cursor, dbiNOLOCK, _rec), $"insert record in {Path}"); }
        finally { FreeBlobs(); }
        Check(DbiSaveChanges(_cursor), $"save changes to {Path}");
    }

    /// <summary>Deletes the record the table is positioned on (after <see cref="SeekForUpdate"/>).</summary>
    public void Delete()
    {
        Check(DbiDeleteRecord(_cursor, _rec), $"delete record in {Path}");
        Check(DbiSaveChanges(_cursor), $"save changes to {Path}");
    }

    /// <summary>Reads the record the cursor is on into the buffer (after an insert: the new record, with its
    /// auto-increment key).</summary>
    public void ReadCurrent() => Check(DbiGetRecord(_cursor, dbiNOLOCK, _rec, IntPtr.Zero), $"read record in {Path}");

    /// <summary>A long integer or auto-increment field; null when blank.</summary>
    public int? GetInt(string field)
    {
        var buf = new byte[4];
        int blank = 0;
        Check(DbiGetField(_cursor, _fields[field].No, _rec, buf, ref blank), $"get {field}");
        return blank != 0 ? null : BitConverter.ToInt32(buf);
    }

    public byte[]? GetBlob(string field)
    {
        var no = _fields[field].No;
        Check(DbiOpenBlob(_cursor, _rec, no, dbiREADONLY), $"open blob {field}");
        try
        {
            Check(DbiGetBlobSize(_cursor, _rec, no, out var size), $"blob size {field}");
            if (size == 0) return [];
            var buf = new byte[size];
            Check(DbiGetBlob(_cursor, _rec, no, 0, size, buf, out _), $"read blob {field}");
            return buf;
        }
        finally { DbiFreeBlob(_cursor, _rec, no); }
    }

    public string? GetString(string field)
    {
        var (no, _, size) = _fields[field];
        var buf = new byte[size + 1];
        int blank = 0;
        Check(DbiGetField(_cursor, no, _rec, buf, ref blank), $"get {field}");
        if (blank != 0) return null;
        int end = Array.IndexOf(buf, (byte)0);
        return Ansi.GetString(buf, 0, end < 0 ? buf.Length : end);
    }

    public DateOnly? GetDate(string field)
    {
        var buf = new byte[8];
        int blank = 0;
        Check(DbiGetField(_cursor, _fields[field].No, _rec, buf, ref blank), $"get {field}");
        if (blank != 0) return null;
        Check(DbiDateDecode(BitConverter.ToInt32(buf), out var m, out var d, out var y), $"decode {field}");
        return new DateOnly(y, m, d);
    }

    private void PutInto(IntPtr buffer, string field, object? value)
    {
        var (no, type, size) = _fields.TryGetValue(field, out var f) ? f : throw new ArgumentException($"{Path} has no field '{field}'");
        byte[]? src = value switch
        {
            null => null,
            DateOnly d when d == DateOnly.MinValue => null,
            DateOnly d => BitConverter.GetBytes(EncodeDate(d)),
            string s when type == 'A' => Zero(Ansi.GetBytes(s.Length > size ? s[..size] : s)),
            double x when type is 'N' or '$' => BitConverter.GetBytes(x),
            decimal x when type is 'N' or '$' => BitConverter.GetBytes((double)x),
            short x when type == 'S' => BitConverter.GetBytes(x),
            int x when type == 'S' => BitConverter.GetBytes(checked((short)x)),
            int x when type is '+' or 'I' => BitConverter.GetBytes(x),
            DateTime t when type == '@' => BitConverter.GetBytes(EncodeTimeStamp(t)),
            _ => throw new ArgumentException($"cannot put {value.GetType().Name} into {field} ({type})"),
        };
        Check(DbiPutField(_cursor, no, buffer, src), $"put {field}");
    }

    private static byte[] Zero(byte[] b) => [.. b, 0];

    private static int EncodeDate(DateOnly d)
    {
        Check(DbiDateEncode((ushort)d.Month, (ushort)d.Day, (short)d.Year, out var v), "date encode");
        return v;
    }

    private static double EncodeTimeStamp(DateTime t)
    {
        Check(DbiTimeStampEncode(EncodeDate(DateOnly.FromDateTime(t)), (int)t.TimeOfDay.TotalMilliseconds, out var v), "timestamp encode");
        return v;
    }

    private static string Describe((string Field, object Value)[] key) => string.Join(", ", key.Select(k => $"{k.Field}={k.Value}"));

    private void FreeBlobs()
    {
        foreach (var no in _openBlobs) DbiFreeBlob(_cursor, _rec, no);
        _openBlobs.Clear();
    }

    public void Dispose()
    {
        FreeBlobs();
        if (_cursor != IntPtr.Zero) DbiCloseCursor(ref _cursor);
        Marshal.FreeHGlobal(_rec);
        Marshal.FreeHGlobal(_key);
    }
}
