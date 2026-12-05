using System.Net;
using System.Text;

namespace IdsTool;

/// <summary>Answers every request with one saved Yahoo chart response (for offline runs on the bench).</summary>
internal sealed class FileHttpHandler(string path) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
        Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(File.ReadAllText(path), Encoding.UTF8, "application/json"),
        });
}
