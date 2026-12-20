using System.Net;
using System.Net.Http;
using FullLineCompletionLspPlugin;
using FullLineCompletion.Tests.TestSupport;
using Xunit;

namespace FullLineCompletion.Tests;

public class TokenizerClientTests
{
    private static TokenizerClient CreateClient(FakeHttpMessageHandler handler, out HttpClient http, string baseUrl = "http://stub")
    {
        http = new HttpClient(handler);
        return new TokenizerClient(http, baseUrl);
    }

    [Fact]
    public async Task EncodeAsync_ReturnsEmptyArray_ForEmptyText_WithoutHttp()
    {
        var handler = new FakeHttpMessageHandler((_, _) => throw new InvalidOperationException("HTTP is not expected"));
        var client = CreateClient(handler, out var http);
        using var httpScope = http;

        Assert.Empty((await client.EncodeAsync(string.Empty, CancellationToken.None))!);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task EncodeAsync_SendsContentWithParseSpecialAndReturnsTokens()
    {
        var handler = new FakeHttpMessageHandler(FakeTokenizer.Respond);
        var client = CreateClient(handler, out var http);
        using var httpScope = http;

        var tokens = await client.EncodeAsync("abc", CancellationToken.None);

        Assert.Equal(new[] { 97, 98, 99 }, tokens);
        var request = Assert.Single(handler.Requests);
        Assert.Equal("POST", request.Method);
        Assert.Equal("http://stub/tokenize", request.Url);
        Assert.Equal("abc", FakeTokenizer.ParseStringProperty(request.Body, "content"));
        Assert.Contains("\"parse_special\":true", request.Body);
    }

    [Fact]
    public async Task EncodeAsync_TrimsTrailingSlashInBaseUrl()
    {
        var handler = new FakeHttpMessageHandler(FakeTokenizer.Respond);
        var client = CreateClient(handler, out var http, "http://stub:8080/");
        using var httpScope = http;

        await client.EncodeAsync("a", CancellationToken.None);

        Assert.Equal("http://stub:8080/tokenize", Assert.Single(handler.Requests).Url);
    }

    [Fact]
    public async Task EncodeAsync_ReturnsNull_WhenServerReturnsError()
    {
        var handler = new FakeHttpMessageHandler((_, _) =>
            FakeHttpMessageHandler.Json("{}", HttpStatusCode.InternalServerError));
        var client = CreateClient(handler, out var http);
        using var httpScope = http;

        Assert.Null(await client.EncodeAsync("abc", CancellationToken.None));
    }

    [Fact]
    public async Task EncodeAsync_ReturnsNull_WhenServerIsUnreachable()
    {
        using var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var unusedPort = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();

        using var http = new HttpClient();
        var client = new TokenizerClient(http, $"http://127.0.0.1:{unusedPort}");

        Assert.Null(await client.EncodeAsync("abc", CancellationToken.None));
    }

    [Fact]
    public async Task EncodeAsync_PropagatesCancellation()
    {
        var handler = new FakeHttpMessageHandler(FakeTokenizer.Respond);
        var client = CreateClient(handler, out var http);
        using var httpScope = http;
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.EncodeAsync("abc", cts.Token));
    }

    [Fact]
    public async Task EncodeAsync_CachesTokensByText()
    {
        var handler = new FakeHttpMessageHandler(FakeTokenizer.Respond);
        var client = CreateClient(handler, out var http);
        using var httpScope = http;

        var first = await client.EncodeAsync("abc", CancellationToken.None);
        var second = await client.EncodeAsync("abc", CancellationToken.None);

        Assert.Equal(first, second);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task EncodeAsync_EvictsOldestEntry_WhenCacheCapacityIsExceeded()
    {
        var handler = new FakeHttpMessageHandler(FakeTokenizer.Respond);
        var client = CreateClient(handler, out var http);
        using var httpScope = http;

        // Ёмкость кэша — 32 записи: 33-я вытесняет самую старую.
        for (int index = 0; index < 33; index++)
            await client.EncodeAsync($"text-{index}", CancellationToken.None);

        Assert.Equal(33, handler.Requests.Count);

        await client.EncodeAsync("text-0", CancellationToken.None);
        Assert.Equal(34, handler.Requests.Count);

        // А недавняя запись остаётся в кэше.
        await client.EncodeAsync("text-32", CancellationToken.None);
        Assert.Equal(34, handler.Requests.Count);
    }

    [Fact]
    public async Task DecodeAsync_ReturnsEmptyString_ForEmptyTokens_WithoutHttp()
    {
        var handler = new FakeHttpMessageHandler((_, _) => throw new InvalidOperationException("HTTP is not expected"));
        var client = CreateClient(handler, out var http);
        using var httpScope = http;

        Assert.Equal(string.Empty, await client.DecodeAsync(Array.Empty<int>(), CancellationToken.None));
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task DecodeAsync_SendsTokensAndReturnsContent()
    {
        var handler = new FakeHttpMessageHandler(FakeTokenizer.Respond);
        var client = CreateClient(handler, out var http, "http://stub:8080/");
        using var httpScope = http;

        var content = await client.DecodeAsync(new[] { 97, 98 }, CancellationToken.None);

        Assert.Equal("ab", content);
        var request = Assert.Single(handler.Requests);
        Assert.Equal("http://stub:8080/detokenize", request.Url);
        Assert.Contains("\"tokens\":[97,98]", request.Body.Replace(" ", string.Empty));
    }

    [Fact]
    public async Task DecodeAsync_ReturnsNull_WhenServerReturnsError()
    {
        var handler = new FakeHttpMessageHandler((_, _) =>
            FakeHttpMessageHandler.Json("{}", HttpStatusCode.ServiceUnavailable));
        var client = CreateClient(handler, out var http);
        using var httpScope = http;

        Assert.Null(await client.DecodeAsync(new[] { 1, 2 }, CancellationToken.None));
    }
}
