using System.Net;
using System.Net.Http;
using System.Text.Json;
using FullLineCompletionLspPlugin;
using FullLineCompletion.Tests.TestSupport;
using Xunit;

namespace FullLineCompletion.Tests;

public class CompletionClientTests
{
    private const string CompletionResponse =
        "{\"choices\":[{\"text\":\"  y := x + 1;\",\"finish_reason\":\"stop\"}]}";

    private const string MultiChoiceResponse = """
        {"choices":[
          {"text":"y := ;","index":0,"finish_reason":"stop","logprobs":{"content":[{"token":"y","logprob":-0.5},{"token":"","logprob":-0.1}]}},
          {"text":"y := 2;","index":1,"finish_reason":"stop","logprobs":{"content":[{"token":"y","logprob":-1.0},{"token":"","logprob":-0.2}]}}
        ]}
        """;

    private static CompletionClient CreateClient(FakeHttpMessageHandler handler, out HttpClient http, string baseUrl = "http://stub")
    {
        http = new HttpClient(handler);
        return new CompletionClient(http, baseUrl);
    }

    private static RequestBody SampleRequest() => new()
    {
        Prompt = "<|fim_prefix|>begin<|fim_suffix|>end.<|fim_middle|>",
        MaxNewTokens = 32,
        StopStrings = new[] { "\r", "\n" },
        Temperature = 0.0f,
        MinP = 0.1f,
        ParseSpecial = true
    };

    [Fact]
    public async Task GetCompletionAsync_PostsRequestBodyAndReturnsChoices()
    {
        var handler = new FakeHttpMessageHandler((_, _) => FakeHttpMessageHandler.Json(CompletionResponse));
        var client = CreateClient(handler, out var http);
        using var httpScope = http;

        var result = await client.GetCompletionAsync(SampleRequest(), CancellationToken.None);

        var candidate = Assert.Single(result);
        Assert.Equal("  y := x + 1;", candidate.Text);
        Assert.Null(candidate.LogProbability);
        var request = Assert.Single(handler.Requests);
        Assert.Equal("POST", request.Method);
        Assert.Equal("http://stub/v1/completions", request.Url);
        using var document = JsonDocument.Parse(request.Body);
        var root = document.RootElement;
        Assert.Equal("<|fim_prefix|>begin<|fim_suffix|>end.<|fim_middle|>", root.GetProperty("prompt").GetString());
        Assert.Equal(32, root.GetProperty("max_tokens").GetInt32());
        Assert.Equal(0, root.GetProperty("temperature").GetDouble());
        Assert.Equal(0.1, root.GetProperty("min_p").GetDouble(), precision: 5);
        Assert.True(root.GetProperty("parse_special").GetBoolean());
        var stop = root.GetProperty("stop").EnumerateArray().Select(e => e.GetString()).ToArray();
        Assert.Equal(new[] { "\r", "\n" }, stop);
        Assert.False(root.TryGetProperty("logit_bias", out _));
        Assert.False(root.TryGetProperty("logprobs", out _));
    }

    [Fact]
    public async Task GetCompletionAsync_ParsesAllChoicesWithLogprobs()
    {
        var handler = new FakeHttpMessageHandler((_, _) => FakeHttpMessageHandler.Json(MultiChoiceResponse));
        var client = CreateClient(handler, out var http);
        using var httpScope = http;

        var result = await client.GetCompletionAsync(SampleRequest(), CancellationToken.None);

        Assert.Equal(2, result.Count);
        Assert.Equal("y := ;", result[0].Text);
        Assert.Equal(-0.6, result[0].LogProbability!.Value, precision: 5);
        Assert.Equal(0, result[0].Index);
        Assert.Equal("y := 2;", result[1].Text);
        Assert.Equal(-1.2, result[1].LogProbability!.Value, precision: 5);
        Assert.Equal(1, result[1].Index);
    }

    [Fact]
    public async Task GetCompletionAsync_ParsesLegacyTokenLogprobsArray()
    {
        const string legacy = """
            {"choices":[{"text":"abc","logprobs":{"tokens":["a","b","c"],"token_logprobs":[-0.1,-0.2,null]}}]}
            """;
        var handler = new FakeHttpMessageHandler((_, _) => FakeHttpMessageHandler.Json(legacy));
        var client = CreateClient(handler, out var http);
        using var httpScope = http;

        var result = await client.GetCompletionAsync(SampleRequest(), CancellationToken.None);

        var candidate = Assert.Single(result);
        Assert.Equal("abc", candidate.Text);
        Assert.Equal(-0.3, candidate.LogProbability!.Value, precision: 5);
    }

    [Fact]
    public async Task GetCompletionAsync_RetriesWithSingleCandidate_WhenServerRejectsMultipleChoices()
    {
        var requestedCounts = new List<int>();
        var handler = new FakeHttpMessageHandler((_, body) =>
        {
            using var document = JsonDocument.Parse(body);
            int n = document.RootElement.GetProperty("n").GetInt32();
            requestedCounts.Add(n);
            return n > 1
                ? FakeHttpMessageHandler.Json("{\"error\":{\"message\":\"n too large\"}}", HttpStatusCode.BadRequest)
                : FakeHttpMessageHandler.Json(CompletionResponse);
        });
        var client = CreateClient(handler, out var http);
        using var httpScope = http;
        var request = SampleRequest();
        request.N = 4;
        request.Logprobs = 1;

        var result = await client.GetCompletionAsync(request, CancellationToken.None);

        var candidate = Assert.Single(result);
        Assert.Equal("  y := x + 1;", candidate.Text);
        Assert.Equal(new[] { 4, 1 }, requestedCounts);
        using var retryDocument = JsonDocument.Parse(handler.Requests[1].Body);
        Assert.Equal(1, retryDocument.RootElement.GetProperty("logprobs").GetInt32());
    }

    [Fact]
    public async Task GetCompletionAsync_SerializesLogitBias_WhenSet()
    {
        var handler = new FakeHttpMessageHandler((_, _) => FakeHttpMessageHandler.Json(CompletionResponse));
        var client = CreateClient(handler, out var http);
        using var httpScope = http;

        var request = SampleRequest();
        request.LogitBias = new[] { new[] { 42, 100 } };

        await client.GetCompletionAsync(request, CancellationToken.None);

        using var document = JsonDocument.Parse(Assert.Single(handler.Requests).Body);
        var bias = document.RootElement.GetProperty("logit_bias").EnumerateArray().Single().EnumerateArray().Select(e => e.GetInt32()).ToArray();
        Assert.Equal(new[] { 42, 100 }, bias);
    }

    [Fact]
    public async Task GetCompletionAsync_TrimsTrailingSlashInBaseUrl()
    {
        var handler = new FakeHttpMessageHandler((_, _) => FakeHttpMessageHandler.Json(CompletionResponse));
        var client = CreateClient(handler, out var http, "http://stub:8080/");
        using var httpScope = http;

        await client.GetCompletionAsync(SampleRequest(), CancellationToken.None);

        Assert.Equal("http://stub:8080/v1/completions", Assert.Single(handler.Requests).Url);
    }

    [Fact]
    public async Task GetCompletionAsync_ReturnsEmpty_WhenServerReturnsError()
    {
        var handler = new FakeHttpMessageHandler((_, _) =>
            FakeHttpMessageHandler.Json("{\"error\":\"boom\"}", HttpStatusCode.InternalServerError));
        var client = CreateClient(handler, out var http);
        using var httpScope = http;

        Assert.Empty(await client.GetCompletionAsync(SampleRequest(), CancellationToken.None));
    }

    [Fact]
    public async Task GetCompletionAsync_ReturnsEmpty_WhenChoicesAreEmpty()
    {
        var handler = new FakeHttpMessageHandler((_, _) => FakeHttpMessageHandler.Json("{\"choices\":[]}"));
        var client = CreateClient(handler, out var http);
        using var httpScope = http;

        Assert.Empty(await client.GetCompletionAsync(SampleRequest(), CancellationToken.None));
    }

    [Fact]
    public async Task GetCompletionAsync_ReturnsEmpty_WhenResponseHasNoChoices()
    {
        var handler = new FakeHttpMessageHandler((_, _) => FakeHttpMessageHandler.Json("{}"));
        var client = CreateClient(handler, out var http);
        using var httpScope = http;

        Assert.Empty(await client.GetCompletionAsync(SampleRequest(), CancellationToken.None));
    }

    [Fact]
    public async Task GetCompletionAsync_ReturnsEmpty_WhenResponseIsNull()
    {
        var handler = new FakeHttpMessageHandler((_, _) => FakeHttpMessageHandler.Json("null"));
        var client = CreateClient(handler, out var http);
        using var httpScope = http;

        Assert.Empty(await client.GetCompletionAsync(SampleRequest(), CancellationToken.None));
    }

    [Fact]
    public async Task GetCompletionAsync_ReadsResponsePropertyNamesCaseInsensitively()
    {
        var handler = new FakeHttpMessageHandler((_, _) => FakeHttpMessageHandler.Json("{\"Choices\":[{\"Text\":\"abc\"}]}"));
        var client = CreateClient(handler, out var http);
        using var httpScope = http;

        var result = await client.GetCompletionAsync(SampleRequest(), CancellationToken.None);
        Assert.Equal("abc", Assert.Single(result).Text);
    }
}
