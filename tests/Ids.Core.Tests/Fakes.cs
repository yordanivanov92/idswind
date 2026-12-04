using System.Net;
using System.Text;

namespace Ids.Core.Tests;

public static class Fixtures
{
    public static string Path_(string relative) => Path.Combine(AppContext.BaseDirectory, "fixtures", relative);
    public static string Text(string relative) => File.ReadAllText(Path_(relative));
}

/// <summary>Serves canned responses and records each request with the fake clock's time.</summary>
public sealed class FakeHandler(Func<HttpRequestMessage, int, HttpResponseMessage> respond, TimeProvider clock) : HttpMessageHandler
{
    public List<(DateTimeOffset Time, Uri Url, string? UserAgent)> Requests { get; } = new();

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        Requests.Add((clock.GetUtcNow(), request.RequestUri!, request.Headers.UserAgent.ToString()));
        return Task.FromResult(respond(request, Requests.Count));
    }

    public static HttpResponseMessage Json(string body, HttpStatusCode code = HttpStatusCode.OK) =>
        new(code) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    public static HttpResponseMessage Fixture(string name, HttpStatusCode code = HttpStatusCode.OK) =>
        Json(Fixtures.Text(Path.Combine("yahoo", name)), code);
}
