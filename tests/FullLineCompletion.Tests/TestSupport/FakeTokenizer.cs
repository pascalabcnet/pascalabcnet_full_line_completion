using System.Net;
using System.Net.Http;
using System.Text.Json;

namespace FullLineCompletion.Tests.TestSupport;

/// <summary>
/// Детерминированная заглушка /tokenize и /detokenize: один символ — один токен,
/// код символа совпадает с id токена.
/// </summary>
internal static class FakeTokenizer
{
    public static HttpResponseMessage Respond(HttpRequestMessage request, string body)
    {
        var path = request.RequestUri!.AbsolutePath;
        if (path == "/tokenize")
        {
            var content = ParseStringProperty(body, "content");
            var tokens = content.Select(c => (int)c).ToArray();
            return FakeHttpMessageHandler.Json(JsonSerializer.Serialize(new { tokens }));
        }

        if (path == "/detokenize")
        {
            using var document = JsonDocument.Parse(body);
            var ids = document.RootElement.GetProperty("tokens").EnumerateArray().Select(e => e.GetInt32()).ToArray();
            var content = new string(ids.Select(id => (char)id).ToArray());
            return FakeHttpMessageHandler.Json(JsonSerializer.Serialize(new { content }));
        }

        return FakeHttpMessageHandler.Json("{}", HttpStatusCode.NotFound);
    }

    public static string ParseStringProperty(string json, string propertyName)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.GetProperty(propertyName).GetString() ?? string.Empty;
    }
}
