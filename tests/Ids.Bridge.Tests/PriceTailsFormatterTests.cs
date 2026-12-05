using System.Globalization;
using System.Text;

namespace Ids.Bridge.Tests;

public class PriceTailsFormatterTests
{
    [Fact]
    public void Formatter_matches_S3_fixture() =>
        Assert.Equal(Fixtures.Bytes("pricetails/reply-ftse.http"), PriceTailsFormatter.Format(Fixtures.Ftse, Fixtures.EnGb));

    [Fact]
    public void No_quote_gives_an_empty_page_the_program_ignores()
    {
        var text = Encoding.ASCII.GetString(PriceTailsFormatter.Format(null, Fixtures.EnGb));
        Assert.EndsWith("\r\n\r\n<html><body></body></html>", text);
        Assert.Contains("Content-Length: 26\r\n", text);
    }

    [Fact]
    public void Pence_and_small_prices_keep_their_decimals_and_volume_is_whole()
    {
        var q = Fixtures.Ftse with { Last = 415.05m, DayHigh = 416.6m, DayLow = 8.12341m, PreviousClose = 410m, Volume = 5404180 };
        var body = PriceTailsFormatter.Body(q, Fixtures.EnGb);
        Assert.Contains("Low  = 8.1234<br>", body);
        Assert.Contains("High = 416.60<br>", body);
        Assert.Contains("Last = 415.05<br>", body);
        Assert.Contains("Close = 410.00<br>", body);
        Assert.Contains("Volume = 5404180<br>", body);
    }

    [Fact]
    public void Numbers_use_the_PC_decimal_separator_without_grouping()
    {
        // Delphi's StrToFloat reads the Windows separator, so a German PC needs "11050,00", never "11.050,00".
        var body = PriceTailsFormatter.Body(Fixtures.Ftse, CultureInfo.GetCultureInfo("de-DE"));
        Assert.Contains("Last = 11050,00<br>", body);
        Assert.Contains("Close = 10939,70<br>", body);
    }

    [Fact]
    public void Date_and_time_are_London_time()
    {
        var summer = Fixtures.Ftse with { Time = new DateTimeOffset(2026, 6, 1, 15, 5, 0, TimeSpan.Zero) };
        var body = PriceTailsFormatter.Body(summer, Fixtures.EnGb);
        Assert.Contains("Date = 01/06/2026<br>Time = 16:05<br>", body);
    }

    [Fact]
    public void Unknown_previous_close_shows_no_change_rather_than_the_whole_price()
    {
        // The program shows Last - Close as the change; a missing Close would read as 0.
        var body = PriceTailsFormatter.Body(Fixtures.Ftse with { PreviousClose = null, Volume = null }, Fixtures.EnGb);
        Assert.Contains("Close = 11050.00<br>", body);
        Assert.Contains("Volume = 0<br>", body);
    }
}
