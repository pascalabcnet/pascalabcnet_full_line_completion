using System.Net;
using System.Net.Http;
using System.Text;

namespace FullLineCompletion.Tests.TestSupport;

internal sealed record RecordedHttpRequest(string Method, string Url, string Body)
{
    public string Path => new Uri(Url).AbsolutePath;
}

internal sealed class FakeHttpMessageHandler : HttpMessageHandler
{
    private readonly Func<HttpRequestMessage, string, HttpResponseMessage> responder;

    public FakeHttpMessageHandler(Func<HttpRequestMessage, string, HttpResponseMessage> responder)
    {
        this.responder = responder;
    }

    public List<RecordedHttpRequest> Requests { get; } = new();

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
        lock (Requests)
            Requests.Add(new RecordedHttpRequest(request.Method.Method, request.RequestUri!.ToString(), body));
        return responder(request, body);
    }

    public static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
}
