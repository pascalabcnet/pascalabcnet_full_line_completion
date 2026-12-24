using System.Net;
using System.Net.Http;
using System.Text.Json;
using FullLineCompletionLspPlugin;
using FullLineCompletion.Tests.TestSupport;
using PascalABCCompiler.Contracts.CodeCompletion;
using Xunit;

namespace FullLineCompletion.Tests;

public class FullLineCompletionProviderTests : IDisposable
{
    private const string CompletionBody = "{\"choices\":[{\"text\":\"  y := x + 1;\",\"finish_reason\":\"stop\"}]}";

    private readonly RegisteredLanguageScope language = new(
        new FakeLanguage(".pas", new[] { "begin", "end" }));

    public void Dispose() => language.Dispose();

    private static CodeCompletionContext ContextAt(string fullText, int caretOffset) =>
        new("test.pas", fullText, caretOffset, 0, caretOffset);

    private static (int Status, string Body) DefaultHandler(StubRequest request) =>
        request.Path switch
        {
            "/v1/completions" => (200, CompletionBody),
            _ => (404, "{}")
        };

    private static int GetUnusedPort()
    {
        using var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    [Fact]
    public void IsEnabled_IsTrue()
    {
        using var env = new EnvironmentScope();
        env.Set(LlamaServerManager.UrlEnvironmentVariable, "http://127.0.0.1:9");
        using var manager = LlamaServerManager.StartNew();

        Assert.True(new FullLineCompletionProvider(manager).IsEnabled);
    }

    [Fact]
    public async Task GetCompletionAsync_ReturnsSuggestionAndBuildsFimPrompt()
    {
        using var env = new EnvironmentScope();
        using var server = new StubLlamaServer(DefaultHandler);
        env.Set(LlamaServerManager.UrlEnvironmentVariable, server.BaseUrl);
        using var manager = LlamaServerManager.StartNew();
        var provider = new FullLineCompletionProvider(manager);

        const string prefix = "begin\n  x := 1;\n  ";
        const string suffix = "\nend.";
        var result = await provider.GetCompletionAsync(
            ContextAt(prefix + suffix, prefix.Length), CancellationToken.None);

        Assert.Equal("  y := x + 1;", result);
        var request = Assert.Single(server.Requests);
        Assert.Equal("/v1/completions", request.Path);
        using var document = JsonDocument.Parse(request.Body);
        Assert.Equal(
            "<|fim_prefix|>begin\n  x := 1;\n  <|fim_suffix|>\nend.<|fim_middle|>",
            document.RootElement.GetProperty("prompt").GetString());
        Assert.Equal(32, document.RootElement.GetProperty("max_tokens").GetInt32());
        Assert.Equal(0, document.RootElement.GetProperty("temperature").GetDouble());
        Assert.True(document.RootElement.GetProperty("parse_special").GetBoolean());
        var stop = document.RootElement.GetProperty("stop").EnumerateArray().Select(e => e.GetString()).ToArray();
        Assert.Contains("\r", stop);
        Assert.Contains("\n", stop);
        Assert.Contains("<|endoftext|>", stop);
    }

    [Fact]
    public async Task GetCompletionAsync_AcceptsTrailingSlashInExternalUrl()
    {
        using var env = new EnvironmentScope();
        using var server = new StubLlamaServer(DefaultHandler);
        env.Set(LlamaServerManager.UrlEnvironmentVariable, server.BaseUrl + "/");
        using var manager = LlamaServerManager.StartNew();
        var provider = new FullLineCompletionProvider(manager);

        const string prefix = "begin\n  x := 1;\n  ";
        var result = await provider.GetCompletionAsync(
            ContextAt(prefix + "end.", prefix.Length), CancellationToken.None);

        Assert.Equal("  y := x + 1;", result);
    }

    [Fact]
    public async Task GetCompletionAsync_ReturnsEmpty_WhenInputIsTooShort()
    {
        using var env = new EnvironmentScope();
        using var server = new StubLlamaServer(DefaultHandler);
        env.Set(LlamaServerManager.UrlEnvironmentVariable, server.BaseUrl);
        using var manager = LlamaServerManager.StartNew();
        var provider = new FullLineCompletionProvider(manager);

        var result = await provider.GetCompletionAsync(ContextAt("ab", 1), CancellationToken.None);

        Assert.Equal(string.Empty, result);
        Assert.Empty(server.Requests);
    }

    [Fact]
    public async Task GetCompletionAsync_ReturnsEmpty_WhenProgramContainsOnlyKeywords()
    {
        using var env = new EnvironmentScope();
        using var server = new StubLlamaServer(DefaultHandler);
        env.Set(LlamaServerManager.UrlEnvironmentVariable, server.BaseUrl);
        using var manager = LlamaServerManager.StartNew();
        var provider = new FullLineCompletionProvider(manager);

        const string prefix = "begin\n";
        var result = await provider.GetCompletionAsync(
            ContextAt(prefix + "end.", prefix.Length), CancellationToken.None);

        Assert.Equal(string.Empty, result);
        Assert.Empty(server.Requests);
    }

    [Fact]
    public async Task GetCompletionAsync_ReturnsEmpty_WhenServerReturnsError()
    {
        using var env = new EnvironmentScope();
        using var server = new StubLlamaServer(_ => (500, "{\"error\":\"boom\"}"));
        env.Set(LlamaServerManager.UrlEnvironmentVariable, server.BaseUrl);
        using var manager = LlamaServerManager.StartNew();
        var provider = new FullLineCompletionProvider(manager);

        const string prefix = "begin\n  x := 1;\n  ";
        var result = await provider.GetCompletionAsync(
            ContextAt(prefix + "end.", prefix.Length), CancellationToken.None);

        Assert.Equal(string.Empty, result);
    }

    [Fact]
    public async Task GetCompletionAsync_ReturnsEmpty_WhenResponseHasNoChoices()
    {
        using var env = new EnvironmentScope();
        using var server = new StubLlamaServer(_ => (200, "{\"choices\":[]}"));
        env.Set(LlamaServerManager.UrlEnvironmentVariable, server.BaseUrl);
        using var manager = LlamaServerManager.StartNew();
        var provider = new FullLineCompletionProvider(manager);

        const string prefix = "begin\n  x := 1;\n  ";
        var result = await provider.GetCompletionAsync(
            ContextAt(prefix + "end.", prefix.Length), CancellationToken.None);

        Assert.Equal(string.Empty, result);
    }

    [Fact]
    public async Task GetCompletionAsync_ReturnsEmpty_WhenServerIsUnreachable()
    {
        using var env = new EnvironmentScope();
        env.Set(LlamaServerManager.UrlEnvironmentVariable, $"http://127.0.0.1:{GetUnusedPort()}");
        using var manager = LlamaServerManager.StartNew();
        var provider = new FullLineCompletionProvider(manager);

        const string prefix = "begin\n  x := 1;\n  ";
        var result = await provider.GetCompletionAsync(
            ContextAt(prefix + "end.", prefix.Length), CancellationToken.None);

        Assert.Equal(string.Empty, result);
    }

    [Fact]
    public async Task GetCompletionAsync_ReturnsEmpty_WhenRuntimeIsNotInstalled()
    {
        using var env = new EnvironmentScope();
        using var dir = new TempDirectory();
        env.Set(LlamaServerManager.UrlEnvironmentVariable, null);
        env.Set(LlamaServerManager.DirEnvironmentVariable, dir.Path);
        using var manager = LlamaServerManager.StartNew();
        var provider = new FullLineCompletionProvider(manager);

        const string prefix = "begin\n  x := 1;\n  ";
        var result = await provider.GetCompletionAsync(
            ContextAt(prefix + "end.", prefix.Length), CancellationToken.None);

        Assert.Equal(string.Empty, result);
    }

    [Fact]
    public async Task GetCompletionAsync_PropagatesCancellation()
    {
        using var env = new EnvironmentScope();
        using var server = new StubLlamaServer(DefaultHandler);
        env.Set(LlamaServerManager.UrlEnvironmentVariable, server.BaseUrl);
        using var manager = LlamaServerManager.StartNew();
        var provider = new FullLineCompletionProvider(manager);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        const string prefix = "begin\n  x := 1;\n  ";
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            provider.GetCompletionAsync(ContextAt(prefix + "end.", prefix.Length), cts.Token));
    }

    [Fact]
    public async Task GetCompletionAsync_TrimsLongPromptViaTokenizer()
    {
        using var env = new EnvironmentScope();
        var completions = new List<string?>();
        using var server = new StubLlamaServer(request =>
        {
            switch (request.Path)
            {
                case "/tokenize":
                {
                    var content = FakeTokenizer.ParseStringProperty(request.Body, "content");
                    var tokens = content.Select(c => (int)c).ToArray();
                    return (200, JsonSerializer.Serialize(new { tokens }));
                }
                case "/detokenize":
                {
                    using var doc = JsonDocument.Parse(request.Body);
                    var ids = doc.RootElement.GetProperty("tokens").EnumerateArray().Select(e => e.GetInt32()).ToArray();
                    return (200, JsonSerializer.Serialize(new { content = new string(ids.Select(id => (char)id).ToArray()) }));
                }
                case "/v1/completions":
                {
                    using var doc = JsonDocument.Parse(request.Body);
                    lock (completions) completions.Add(doc.RootElement.GetProperty("prompt").GetString());
                    return (200, CompletionBody);
                }
                default:
                    return (404, "{}");
            }
        });
        env.Set(LlamaServerManager.UrlEnvironmentVariable, server.BaseUrl);
        using var manager = LlamaServerManager.StartNew();
        var provider = new FullLineCompletionProvider(manager);

        var prefix = new string('a', 500);
        var suffix = new string('b', 100);
        var result = await provider.GetCompletionAsync(
            ContextAt(prefix + suffix, prefix.Length), CancellationToken.None);

        Assert.Equal("  y := x + 1;", result);
        var prompt = Assert.Single(completions);
        var expectedPrefix = new string('a', 313); // 448 * 0.7
        var expectedSuffix = new string('b', 100); // 100 <= 134, суффикс не режется
        Assert.Equal(
            "<|fim_prefix|>" + expectedPrefix + "<|fim_suffix|>" + expectedSuffix + "<|fim_middle|>",
            prompt);
        Assert.Equal(2, server.Requests.Count(r => r.Path == "/tokenize"));
        Assert.Equal(2, server.Requests.Count(r => r.Path == "/detokenize"));
    }
}
