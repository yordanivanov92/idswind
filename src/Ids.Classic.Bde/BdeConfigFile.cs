using System.Text;

namespace Ids.Classic.Bde;

/// <summary>
/// BDE's configuration file (IDAPI32.CFG), as far as setup needs it: read one value and change it, keeping every
/// other byte. BDE takes NET DIR from this file, not from the registry (seen on the Wine bench).
/// Layout as seen in BDE 5.2's own file: a folder is <c>03 00 00 00</c> name <c>00</c> <c>01 00</c>, its entries,
/// then <c>02 00</c>; a value is <c>03 00 01 00</c> name <c>00</c> <c>04 00</c> text <c>00</c>. A file that does
/// not follow this layout exactly (and round-trip byte for byte) is refused: nothing is read or changed.
/// </summary>
public static class BdeConfigFile
{
    private static readonly Encoding Ansi;

    static BdeConfigFile()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        Ansi = Encoding.GetEncoding(1252);
    }

    private sealed class Node(string name, string? value, List<Node>? children)
    {
        public string Name { get; } = name;
        public string? Value { get; set; } = value;
        public List<Node>? Children { get; } = children;
    }

    public static string? Get(byte[] cfg, params string[] path) => Find(Parse(cfg), path)?.Value;

    /// <summary>The file with the value at <paramref name="path"/> changed; null when the file is not readable or
    /// the path is not there.</summary>
    public static byte[]? Set(byte[] cfg, string value, params string[] path)
    {
        var top = Parse(cfg);
        if (Find(top, path) is not { Value: not null } node) return null;
        node.Value = value;
        return Write(top!);
    }

    /// <summary>BDE's default configuration with NET DIR set for IDS Charting.</summary>
    public static byte[] Default() => Write(
    [
        new("DRIVERS", null, [new("PARADOX", null, [new("INIT", null, [new("NET DIR", @"C:\IDSWin\NetDir", null)])])]),
        new("DATABASES", null, []),
    ]);

    private static Node? Find(List<Node>? nodes, string[] path)
    {
        Node? found = null;
        foreach (var name in path)
        {
            found = nodes?.FirstOrDefault(n => string.Equals(n.Name, name, StringComparison.OrdinalIgnoreCase));
            if (found is null) return null;
            nodes = found.Children;
        }
        return found;
    }

    private static List<Node>? Parse(byte[] cfg)
    {
        try
        {
            int p = 0;
            var top = new List<Node>();
            while (p < cfg.Length) top.Add(ReadNode(cfg, ref p));
            return Write(top).AsSpan().SequenceEqual(cfg) ? top : null;
        }
        catch (FormatException) { return null; }
    }

    private static Node ReadNode(byte[] b, ref int p)
    {
        if (U16(b, ref p) != 3) throw new FormatException();
        var kind = U16(b, ref p);
        var name = Text(b, ref p);
        if (kind == 0)
        {
            if (U16(b, ref p) != 1) throw new FormatException();
            var children = new List<Node>();
            while (true)
            {
                if (p + 2 <= b.Length && b[p] == 2 && b[p + 1] == 0) { p += 2; return new Node(name, null, children); }
                children.Add(ReadNode(b, ref p));
            }
        }
        if (kind == 1)
        {
            if (U16(b, ref p) != 4) throw new FormatException();
            return new Node(name, Text(b, ref p), null);
        }
        throw new FormatException();
    }

    private static int U16(byte[] b, ref int p)
    {
        if (p + 2 > b.Length) throw new FormatException();
        var v = b[p] | b[p + 1] << 8;
        p += 2;
        return v;
    }

    private static string Text(byte[] b, ref int p)
    {
        int end = Array.IndexOf(b, (byte)0, p);
        if (end < 0) throw new FormatException();
        var s = Ansi.GetString(b, p, end - p);
        p = end + 1;
        return s;
    }

    private static byte[] Write(List<Node> nodes)
    {
        var o = new List<byte>();
        foreach (var n in nodes) WriteNode(o, n);
        return o.ToArray();
    }

    private static void WriteNode(List<byte> o, Node n)
    {
        o.AddRange([3, 0, n.Children is null ? (byte)1 : (byte)0, 0]);
        o.AddRange(Ansi.GetBytes(n.Name)); o.Add(0);
        if (n.Children is null)
        {
            o.AddRange([4, 0]); o.AddRange(Ansi.GetBytes(n.Value ?? "")); o.Add(0);
            return;
        }
        o.AddRange([1, 0]);
        foreach (var c in n.Children) WriteNode(o, c);
        o.AddRange([2, 0]);
    }
}
