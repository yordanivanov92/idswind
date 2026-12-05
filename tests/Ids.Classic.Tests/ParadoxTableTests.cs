using Ids.Classic.Paradox;

namespace Ids.Classic.Tests;

public class ParadoxTableTests
{
    [Fact]
    public void Reads_history_row_for_Barclays()
    {
        TestData.RequireData();
        var r = TestData.Row("shared/History.DB", "Market", "LO,0001");
        Assert.Equal("Barclays Bank PLC (TO)", r["Title"]);
        Assert.Equal(new DateOnly(1980, 1, 1), r["Started"]);
        Assert.Equal(new DateOnly(2003, 10, 3), r["Updated"]);
        Assert.Equal(100.0, r["Factor"]);
        Assert.Equal(526.0, r["Slot"]);
        Assert.Equal(26.3509, (double)r["Lowest price"]!, 6);
        Assert.Equal(240, ((byte[])r["Days"]!).Length);
    }

    [Fact]
    public void Lists_history_schema()
    {
        TestData.RequireData();
        var t = ParadoxTable.Open(TestData.Path_("shared/History.DB"));
        Assert.Equal(("Market", 'A', 7), t.Fields[0]);
        Assert.Equal(("Days", 'B', 250), t.Fields.Single(f => f.Name == "Days"));
        Assert.Equal(27, t.Fields.Count);
    }

    [Fact]
    public void Field_list_is_read_from_the_header_alone()
    {
        // BDE writes open a table per instrument: reading its whole .DB and 50 MB .MB each time made a run slow
        TestData.RequireData();
        foreach (var table in new[] { "shared/History.DB", "shared/LO_DATA.DB", "shared/Category.DB", "private.V20/symbols.DB" })
            Assert.Equal(ParadoxTable.Open(TestData.Path_(table)).Fields, ParadoxTable.ReadFields(TestData.Path_(table)));
    }

    [Fact]
    public void Symbols_table_has_reuters_symbol()
    {
        TestData.RequireData();
        var t = ParadoxTable.Open(TestData.Path_("private.V20/symbols.DB"));
        var rows = t.Records().ToList();
        Assert.Equal(5523, rows.Count);
        Assert.Equal("BARC.L", rows.Single(r => (string?)r["IDSKey"] == "LO,0001")["Reuters Symbol"]);
        Assert.Equal(".FTSE", rows.Single(r => (string?)r["IDSKey"] == "MS,0002")["Reuters Symbol"]);
        Assert.Null(rows.Single(r => (string?)r["IDSKey"] == "LO,0001")["Multiplier"]);
    }

    [Fact]
    public void Record_count_matches_header()
    {
        TestData.RequireData();
        var t = ParadoxTable.Open(TestData.Path_("shared/History.DB"));
        Assert.Equal(t.RecordCount, t.Records().Count());
    }
}
