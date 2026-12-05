using System.Globalization;
using System.Text;
using Ids.Core.Model;
using Ids.Core.Time;

namespace Ids.Bridge;

/// <summary>The old cod3.pl reply that ReutersPriceServer.exe parses (docs/spikes/S3-price-tails.md).</summary>
public static class PriceTailsFormatter
{
    public const string EmptyBody = "<html><body></body></html>";

    /// <summary>The whole HTTP/1.0 response. No quote gives an empty page, which the program ignores.</summary>
    public static byte[] Format(Quote? q, CultureInfo? culture = null) => Response("200 OK", Body(q, culture));

    /// <summary>Each value ends with &lt;br&gt;: the parser reads up to the next '&lt;' and drops the last
    /// character of a value at the very end. Numbers go through Delphi's StrToFloat, which uses the
    /// PC's decimal separator, so they are written with that separator and no grouping.</summary>
    public static string Body(Quote? q, CultureInfo? culture = null)
    {
        if (q is null) return EmptyBody;
        var nf = new NumberFormatInfo { NumberDecimalSeparator = (culture ?? CultureInfo.CurrentCulture).NumberFormat.NumberDecimalSeparator };
        string P(decimal v) => v.ToString("0.00##", nf);
        var london = LondonCalendar.ToLondonTime(q.Time);
        return new StringBuilder("<html><body>")
            .Append("Low  = ").Append(P(q.DayLow)).Append("<br>")
            .Append("High = ").Append(P(q.DayHigh)).Append("<br>")
            .Append("Last = ").Append(P(q.Last)).Append("<br>")
            // The program shows Last - Close as the change; with no close it would show the whole price.
            .Append("Close = ").Append(P(q.PreviousClose ?? q.Last)).Append("<br>")
            .Append("Volume = ").Append((q.Volume ?? 0).ToString(CultureInfo.InvariantCulture)).Append("<br>")
            .Append("Date = ").Append(london.ToString("dd'/'MM'/'yyyy", CultureInfo.InvariantCulture)).Append("<br>")
            .Append("Time = ").Append(london.ToString("HH':'mm", CultureInfo.InvariantCulture)).Append("<br>")
            .Append("</body></html>")
            .ToString();
    }

    internal static byte[] Response(string status, string body)
    {
        var bytes = Encoding.ASCII.GetBytes(body);
        var head = Encoding.ASCII.GetBytes($"HTTP/1.0 {status}\r\nContent-Type: text/html\r\nContent-Length: {bytes.Length}\r\n\r\n");
        return [.. head, .. bytes];
    }
}
