using Ids.Core.Universe;

namespace Ids.Core.Tests;

public class UniverseTests
{
    private static IReadOnlyList<(string Name, string Epic)> Parse(string file) =>
        WikipediaConstituents.Parse(Fixtures.Text(Path.Combine("wikipedia", file)));

    [Theory]
    [InlineData("BARC", "BARC.L")]
    [InlineData("BT.A", "BT-A.L")]
    [InlineData("BP.", "BP.L")]
    [InlineData("RR.", "RR.L")]
    [InlineData(" iii ", "III.L")]
    public void Epic_to_yahoo_handles_dots(string epic, string yahoo) => Assert.Equal(yahoo, Epic.ToYahoo(epic));

    [Fact]
    public void Parses_ftse100_fixture()
    {
        var c = Parse("FTSE_100_Index.html");
        Assert.InRange(c.Count, 98, 102);
        Assert.Contains(c, x => x.Epic == "BARC" && x.Name == "Barclays");
        Assert.Contains(c, x => x.Epic == "BT.A");
        Assert.Equal(("3i", "III"), c[0]);
    }

    [Fact]
    public void Parses_ftse250_fixture()
    {
        var c = Parse("FTSE_250_Index.html");
        Assert.InRange(c.Count, 245, 255);
        Assert.Contains(c, x => x.Epic == "FOUR" && x.Name == "4imprint");
        Assert.DoesNotContain(c, x => x.Epic.Contains('[') || x.Epic.Length == 0);
    }

    [Fact]
    public void Parse_rejects_page_without_constituents_table()
    {
        Assert.Empty(WikipediaConstituents.Parse("<html><body><table class=\"wikitable\"><tr><th>Year</th></tr></table></body></html>"));
    }

    [Fact]
    public void Builder_keeps_leavers_and_dedupes()
    {
        var ftse100 = new[] { ("Barclays", "BARC"), ("BT Group", "BT.A") };
        var ftse250 = new[] { ("4imprint", "FOUR"), ("Barclays dup", "BARC") };
        var etfs = new[] { new UniverseEntry("ISF.L", "iShares Core FTSE 100", "ETF", "ETF") };
        var previous = new[]
        {
            new UniverseEntry("^FTSE", "FTSE 100 Index", "Index", "Index"),
            new UniverseEntry("OLD.L", "Old Leaver", "Stock", "FTSE250"),
            new UniverseEntry("BARC.L", "Barclays", "Stock", "FTSE100"),
        };

        var u = UniverseBuilder.Build(ftse100, ftse250, etfs, previous);

        Assert.Equal(new[] { "^FTSE", "^FTMC", "BARC.L", "BT-A.L", "FOUR.L", "ISF.L", "OLD.L" }, u.Select(x => x.Symbol));
        Assert.Equal(new UniverseEntry("FOUR.L", "4imprint", "Stock", "FTSE250"), u.Single(x => x.Symbol == "FOUR.L"));
        Assert.Equal("FTSE100", u.Single(x => x.Symbol == "BARC.L").Source);
        // a leaver keeps updating, but is no longer in either index (IDS Charts lists it under Other)
        Assert.Equal(new UniverseEntry("OLD.L", "Old Leaver", "Stock", "Former"), u.Single(x => x.Symbol == "OLD.L"));
    }

    [Fact]
    public void Etf_list_created_with_defaults()
    {
        var path = Path.Combine(Path.GetTempPath(), $"etfs-{Guid.NewGuid():N}.txt");
        try
        {
            var etfs = EtfList.Load(path);
            Assert.True(File.Exists(path));
            Assert.Equal(new[] { "ISF.L", "VMID.L", "CSPX.L", "VWRL.L", "IGLT.L", "SGLN.L" }, etfs.Select(e => e.Symbol));
            Assert.All(etfs, e => Assert.Equal(("ETF", "ETF"), (e.Kind, e.Source)));
            Assert.All(etfs, e => Assert.False(string.IsNullOrWhiteSpace(e.Name)));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Etf_list_reads_symbols_names_and_comments()
    {
        var path = Path.Combine(Path.GetTempPath(), $"etfs-{Guid.NewGuid():N}.txt");
        File.WriteAllLines(path, new[] { "# my ETFs", "", "isf.l, iShares Core FTSE 100", "  CSPX.L  ", "VUKE.L,Vanguard FTSE 100 # comment" });
        try
        {
            Assert.Equal(new[]
            {
                new UniverseEntry("ISF.L", "iShares Core FTSE 100", "ETF", "ETF"),
                new UniverseEntry("CSPX.L", "CSPX.L", "ETF", "ETF"),
                new UniverseEntry("VUKE.L", "Vanguard FTSE 100", "ETF", "ETF"),
            }, EtfList.Load(path));
        }
        finally { File.Delete(path); }
    }
}
