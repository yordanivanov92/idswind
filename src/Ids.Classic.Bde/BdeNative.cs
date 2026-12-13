using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace Ids.Classic.Bde;

/// <summary>Borland Database Engine 5 API (IDAPI32.DLL, 32-bit, stdcall). Only what the classic writer needs.</summary>
internal static class BdeNative
{
    private const string Dll = "IDAPI32.DLL";

    // enums from BDE.H
    public const int dbiREADWRITE = 0, dbiREADONLY = 1;
    public const int dbiOPENSHARED = 0, dbiOPENEXCL = 1;
    public const int xltFIELD = 2;
    public const int dbiNOLOCK = 0, dbiWRITELOCK = 1;
    public const ushort DBIERR_NONE = 0;
    public const ushort DBIERR_EOF = 0x2202;          // 8706 "At end of table"
    public const ushort DBIERR_RECNOTFOUND = 0x2206;  // 8710 "Record/Key not found"

    static BdeNative()
    {
        NativeLibrary.SetDllImportResolver(typeof(BdeNative).Assembly, Resolve);
    }

    /// <summary>Loads IDAPI32.DLL from the installed BDE folder (never a stray copy next to IdsWinV2).</summary>
    private static IntPtr Resolve(string name, Assembly asm, DllImportSearchPath? path)
    {
        if (!string.Equals(name, Dll, StringComparison.OrdinalIgnoreCase)) return IntPtr.Zero;
        foreach (var dir in CandidateDirs())
        {
            var file = Path.Combine(dir, Dll);
            if (File.Exists(file) && NativeLibrary.TryLoad(file, out var h)) return h;
        }
        return IntPtr.Zero;
    }

    public static IEnumerable<string> CandidateDirs()
    {
        if (OperatingSystem.IsWindows())
        {
            foreach (var key in new[] { @"SOFTWARE\Borland\Database Engine", @"SOFTWARE\WOW6432Node\Borland\Database Engine" })
            {
                var dllPath = Registry.LocalMachine.OpenSubKey(key)?.GetValue("DLLPATH") as string;
                if (!string.IsNullOrEmpty(dllPath))
                    foreach (var d in dllPath.Split(';', StringSplitOptions.RemoveEmptyEntries)) yield return d;
            }
        }
        yield return @"C:\Program Files (x86)\Borland\Common Files\BDE";
        yield return @"C:\Program Files\Borland\Common Files\BDE";
    }

    /// <summary>BDE.H defines DbiInit(env) as a macro for DbiInitFn(DBIINTFVER, env). DBIINTFVER is
    /// DECIMAL 500 for BDE 5.x (400 for 4.x); 0x0500 is rejected with 0x2F01 "Interface mismatch"
    /// (spike S2: every value up to 0x01FF is accepted by BDE 5.2.0.2, 0x0200 and above are not).</summary>
    [DllImport(Dll)] public static extern ushort DbiInitFn(ushort interfaceVersion, IntPtr env);

    public static ushort DbiInit(IntPtr env)
    {
        ushort r = 0;
        foreach (ushort version in new ushort[] { 500, 400 })
        {
            r = DbiInitFn(version, env);
            if (r == DBIERR_NONE) return r;
        }
        return r;
    }
    [DllImport(Dll)] public static extern ushort DbiExit();

    [DllImport(Dll, CharSet = CharSet.Ansi)]
    public static extern ushort DbiOpenDatabase(string? dbName, string? dbType, int openMode, int shareMode,
        string? password, ushort optFields, IntPtr optFieldDescs, IntPtr optParams, out IntPtr hDb);

    [DllImport(Dll)] public static extern ushort DbiCloseDatabase(ref IntPtr hDb);

    [DllImport(Dll, CharSet = CharSet.Ansi)]
    public static extern ushort DbiOpenTable(IntPtr hDb, string tableName, string? driverType, string? indexName,
        string? indexTagName, ushort indexId, int openMode, int shareMode, int xltMode, int uniDirectional,
        IntPtr optParams, out IntPtr hCursor);

    [DllImport(Dll)] public static extern ushort DbiCloseCursor(ref IntPtr hCursor);
    [DllImport(Dll)] public static extern ushort DbiInitRecord(IntPtr hCursor, IntPtr recBuf);
    [DllImport(Dll)] public static extern ushort DbiPutField(IntPtr hCursor, ushort field, IntPtr recBuf, byte[]? src);
    [DllImport(Dll)] public static extern ushort DbiGetField(IntPtr hCursor, ushort field, IntPtr recBuf, byte[] dest, ref int isBlank);
    [DllImport(Dll)] public static extern ushort DbiGetRecordForKey(IntPtr hCursor, int directKey, ushort fields, ushort len, IntPtr key, IntPtr recBuf);
    [DllImport(Dll)] public static extern ushort DbiGetRecord(IntPtr hCursor, int lockType, IntPtr recBuf, IntPtr recProps);
    [DllImport(Dll)] public static extern ushort DbiInsertRecord(IntPtr hCursor, int lockType, IntPtr recBuf);
    [DllImport(Dll)] public static extern ushort DbiDeleteRecord(IntPtr hCursor, IntPtr recBuf);
    [DllImport(Dll)] public static extern ushort DbiTimeStampEncode(int date, int time, out double timeStamp);
    [DllImport(Dll)] public static extern ushort DbiModifyRecord(IntPtr hCursor, IntPtr recBuf, int freeLock);
    /// <summary>Forces the cursor's buffered changes to disk. Without it, changes made while another
    /// process (IdsWinV2) has the table open stay in BDE's shared buffers until the LAST process
    /// closes the table, and are lost if that process is killed (spike S2).</summary>
    [DllImport(Dll)] public static extern ushort DbiSaveChanges(IntPtr hCursor);
    [DllImport(Dll)] public static extern ushort DbiRelRecordLock(IntPtr hCursor, int all);
    [DllImport(Dll)] public static extern ushort DbiOpenBlob(IntPtr hCursor, IntPtr recBuf, ushort field, int openMode);
    [DllImport(Dll)] public static extern ushort DbiPutBlob(IntPtr hCursor, IntPtr recBuf, ushort field, uint offset, uint len, byte[] src);
    [DllImport(Dll)] public static extern ushort DbiTruncateBlob(IntPtr hCursor, IntPtr recBuf, ushort field, uint len);
    [DllImport(Dll)] public static extern ushort DbiFreeBlob(IntPtr hCursor, IntPtr recBuf, ushort field);
    [DllImport(Dll)] public static extern ushort DbiGetBlobSize(IntPtr hCursor, IntPtr recBuf, ushort field, out uint size);
    [DllImport(Dll)] public static extern ushort DbiGetBlob(IntPtr hCursor, IntPtr recBuf, ushort field, uint offset, uint len, byte[] dest, out uint read);
    [DllImport(Dll)] public static extern ushort DbiDateEncode(ushort month, ushort day, short year, out int date);
    [DllImport(Dll)] public static extern ushort DbiDateDecode(int date, out ushort month, out ushort day, out short year);
    [DllImport(Dll, CharSet = CharSet.Ansi)] public static extern ushort DbiGetErrorString(ushort result, StringBuilder text);
    [DllImport(Dll, CharSet = CharSet.Ansi)] public static extern ushort DbiGetErrorContext(short context, StringBuilder text);
    [DllImport(Dll, CharSet = CharSet.Ansi)] public static extern ushort DbiSetPrivateDir(string dir);

    public static void Check(ushort result, string what)
    {
        if (result == DBIERR_NONE) return;
        throw new BdeException(result, what, Describe(result));
    }

    public static string Describe(ushort result)
    {
        var sb = new StringBuilder(1024);
        try
        {
            DbiGetErrorString(result, sb);
            var text = sb.ToString();
            foreach (short ctx in new short[] { 1, 2, 3, 4, 5, 6, 7, 8 }) // ecTABLENAME, ecFIELDNAME, ... best effort
            {
                var c = new StringBuilder(1024);
                if (DbiGetErrorContext(ctx, c) == DBIERR_NONE && c.Length > 0) text += $" [{c}]";
            }
            return text;
        }
        catch (Exception) { return ""; }
    }
}

public sealed class BdeException(ushort code, string operation, string text)
    : Exception($"BDE error {code} (0x{code:X4}) in {operation}: {text}")
{
    public ushort Code { get; } = code;
}
