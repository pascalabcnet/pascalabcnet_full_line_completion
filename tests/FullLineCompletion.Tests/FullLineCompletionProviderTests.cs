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

    private static CodeCompletionContext ContextAt(string fullText, int caretOffset)
    {
        int line = 0;
        int lineStart = 0;
        for (int i = 0; i < caretOffset; i++)
        {
            if (fullText[i] == '\n')
            {
                line++;
                lineStart = i + 1;
            }
        }

        return new("test.pas", fullText, caretOffset, line, caretOffset - lineStart);
    }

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
        Assert.Equal(FullLineCompletionProvider.TEMPERATURE_PARAM, document.RootElement.GetProperty("temperature").GetDouble(), precision: 5);
        Assert.Equal(FullLineCompletionProvider.CANDIDATES_TO_GENERATE, document.RootElement.GetProperty("n").GetInt32());
        Assert.Equal(1, document.RootElement.GetProperty("logprobs").GetInt32());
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

        var prefix = "begin\n//" + new string('a', 490) + "\n  ";
        var suffix = "\nend.";
        var result = await provider.GetCompletionAsync(
            ContextAt(prefix + suffix, prefix.Length), CancellationToken.None);

        Assert.Equal("  y := x + 1;", result);
        var prompt = Assert.Single(completions);
        var expectedPrefix = new string('a', 310) + "\n  "; // последние 313 символов очищенного префикса
        var expectedSuffix = "\nend."; // 5 <= 134, суффикс не режется
        Assert.Equal(
            "<|fim_prefix|>" + expectedPrefix + "<|fim_suffix|>" + expectedSuffix + "<|fim_middle|>",
            prompt);
        Assert.Equal(2, server.Requests.Count(r => r.Path == "/tokenize"));
        Assert.Equal(2, server.Requests.Count(r => r.Path == "/detokenize"));
    }

    [Fact]
    public async Task GetCompletionAsync_SelectsHighestProbabilityCandidatePassingSyntaxFilter()
    {
        const string candidatesBody = """
            {"choices":[
              {"text":"y := ;","index":0,"finish_reason":"stop","logprobs":{"content":[{"logprob":-0.2}]}},
              {"text":"y := 2;","index":1,"finish_reason":"stop","logprobs":{"content":[{"logprob":-1.0}]}},
              {"text":"z := 2;","index":2,"finish_reason":"stop","logprobs":{"content":[{"logprob":-0.5}]}}
            ]}
            """;
        using var env = new EnvironmentScope();
        using var server = new StubLlamaServer(_ => (200, candidatesBody));
        env.Set(LlamaServerManager.UrlEnvironmentVariable, server.BaseUrl);
        using var manager = LlamaServerManager.StartNew();
        var provider = new FullLineCompletionProvider(manager);

        const string prefix = "begin\n  x := 1;\n  ";
        var result = await provider.GetCompletionAsync(
            ContextAt(prefix + "\nend.", prefix.Length), CancellationToken.None);

        // Вариант с максимальной вероятностью синтаксически битый,
        // из оставшихся самый вероятный — z := 2;, а не следующий по индексу.
        Assert.Equal("z := 2;", result);
    }

    [Fact]
    public void OrderCandidatesByProbability_SortsAndDeduplicatesText()
    {
        var candidates = new[]
        {
            new CompletionCandidate("same", -1.0, 2),
            new CompletionCandidate("same", -0.5, 1),
            new CompletionCandidate("other", null, 0),
            new CompletionCandidate("same", -0.5, 3)
        };

        var ordered = FullLineCompletionProvider.OrderCandidatesByProbability(candidates);

        Assert.Equal(new[] { "same", "other" }, ordered.Select(c => c.Text));
        Assert.Equal(-0.5, ordered[0].LogProbability);
    }

    [Fact]
    public async Task GetCompletionAsync_ReturnsEmpty_WhenNoCandidatePassesSyntaxFilter()
    {
        const string candidatesBody = """
            {"choices":[
              {"text":"y := ;","index":0,"finish_reason":"stop","logprobs":{"content":[{"logprob":-0.1}]}},
              {"text":"if x then begin","index":1,"finish_reason":"stop","logprobs":{"content":[{"logprob":-0.2}]}}
            ]}
            """;
        using var env = new EnvironmentScope();
        using var server = new StubLlamaServer(_ => (200, candidatesBody));
        env.Set(LlamaServerManager.UrlEnvironmentVariable, server.BaseUrl);
        using var manager = LlamaServerManager.StartNew();
        var provider = new FullLineCompletionProvider(manager);

        const string prefix = "begin\n  x := 1;\n  ";
        var result = await provider.GetCompletionAsync(
            ContextAt(prefix + "\nend.", prefix.Length), CancellationToken.None);

        Assert.Equal(string.Empty, result);
    }

    [Fact]
    public async Task GetCompletionAsync_TrimsDuplicatedSuffixFromCompletion()
    {
        const string candidatesBody = """
            {"choices":[{"text":"x=0 then","index":0,"finish_reason":"stop","logprobs":{"content":[{"logprob":-0.1}]}}]}
            """;
        using var env = new EnvironmentScope();
        using var server = new StubLlamaServer(_ => (200, candidatesBody));
        env.Set(LlamaServerManager.UrlEnvironmentVariable, server.BaseUrl);
        using var manager = LlamaServerManager.StartNew();
        var provider = new FullLineCompletionProvider(manager);

        const string prefix = "program P;\nvar x: integer;\nbegin\n  if ";
        const string suffix = " then\n    writeln('ok');\nend.";
        var result = await provider.GetCompletionAsync(
            ContextAt(prefix + suffix, prefix.Length), CancellationToken.None);

        Assert.Equal("x=0", result);
    }

    [Fact]
    public async Task GetCompletionAsync_FallsBackToUntrimmed_WhenTrimmingBreaksSyntax()
    {
        const string candidatesBody = """
            {"choices":[{"text":"Sin(x)","index":0,"finish_reason":"stop","logprobs":{"content":[{"logprob":-0.1}]}}]}
            """;
        using var env = new EnvironmentScope();
        using var server = new StubLlamaServer(_ => (200, candidatesBody));
        env.Set(LlamaServerManager.UrlEnvironmentVariable, server.BaseUrl);
        using var manager = LlamaServerManager.StartNew();
        var provider = new FullLineCompletionProvider(manager);

        const string prefix = "program P;\nbegin\n  writeln(";
        const string suffix = ");\nend.";
        var result = await provider.GetCompletionAsync(
            ContextAt(prefix + suffix, prefix.Length), CancellationToken.None);

        Assert.Equal("Sin(x)", result);
    }

    [Fact]
    public async Task GetCompletionAsync_TrimsDuplicatedVarTypeBeforeFilter()
    {
        const string candidatesBody = """
            {"choices":[{"text":"a,b: integer;","index":0,"finish_reason":"stop","logprobs":{"content":[{"logprob":-0.1}]}}]}
            """;
        using var env = new EnvironmentScope();
        using var server = new StubLlamaServer(_ => (200, candidatesBody));
        env.Set(LlamaServerManager.UrlEnvironmentVariable, server.BaseUrl);
        using var manager = LlamaServerManager.StartNew();
        var provider = new FullLineCompletionProvider(manager);

        const string prefix = "program P;\nvar ";
        const string suffix = ": integer;\nbegin\nend.";
        var result = await provider.GetCompletionAsync(
            ContextAt(prefix + suffix, prefix.Length), CancellationToken.None);

        Assert.Equal("a,b", result);
    }
}
