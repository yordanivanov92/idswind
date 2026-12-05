using Ids.Core.Mapping;

namespace Ids.Core.Tests;

public sealed class MappingFileTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"mapping-{Guid.NewGuid():N}.csv");

    public void Dispose() => File.Delete(_path);

    [Fact]
    public void Round_trips_keys_with_commas_and_notes_with_quotes()
    {
        var entries = new[]
        {
            new MappingEntry("BARC.L", "LO,0001", "link", 0.9215m, "Barclays Bank PLC (TO); reuters"),
            new MappingEntry("SHEL.L", null, "new", null, "never \"Shell Transport\" (spec 7.3)"),
        };
        MappingFile.Save(_path, entries);

        var loaded = MappingFile.Load(_path);

        Assert.Equal(entries, loaded.Values.OrderBy(e => e.Symbol));
        Assert.Same(loaded["barc.l"], loaded["BARC.L"]);
        Assert.StartsWith("symbol,ids_key,decision,ratio,note", File.ReadAllText(_path).Split('\n').First(l => !l.StartsWith('#')));
    }

    [Fact]
    public void Skips_comments_and_blank_lines()
    {
        File.WriteAllText(_path, "# reviewed 2026-12-04\nsymbol,ids_key,decision,ratio,note\n\n^FTSE,\"MS,0002\",link,1,\n");
        Assert.Equal(new MappingEntry("^FTSE", "MS,0002", "link", 1m, ""), Assert.Single(MappingFile.Load(_path)).Value);
    }

    [Theory]
    [InlineData("BARC.L,,link,1,", "link needs an IDS key")]
    [InlineData("BARC.L,\"LO,0001\",maybe,1,", "decision")]
    [InlineData("BARC.L,\"LO,0001\",link,abc,", "ratio")]
    [InlineData("BARC.L,\"LO,0001\",link", "5 columns")]
    public void Bad_rows_fail_with_the_line_number(string row, string message)
    {
        File.WriteAllText(_path, "symbol,ids_key,decision,ratio,note\n" + row + "\n");
        var e = Assert.Throws<FormatException>(() => MappingFile.Load(_path));
        Assert.Contains("line 2", e.Message);
        Assert.Contains(message, e.Message);
    }

    [Fact]
    public void Same_ids_key_linked_twice_is_rejected()
    {
        File.WriteAllText(_path, "symbol,ids_key,decision,ratio,note\nA.L,\"LO,0001\",link,1,\nB.L,\"LO,0001\",link,1,\n");
        Assert.Contains("LO,0001", Assert.Throws<FormatException>(() => MappingFile.Load(_path)).Message);
    }
}
