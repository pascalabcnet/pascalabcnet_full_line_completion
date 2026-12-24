using System.Net;
using System.Net.Http;
using System.Text.Json;
using FullLineCompletionLspPlugin;
using FullLineCompletion.Tests.TestSupport;
using PascalABCCompiler.Contracts.CodeCompletion;
using Xunit;

namespace FullLineCompletion.Tests;

public class PromptBuilderTests : IDisposable
{
    private const int CharBudget = 512 - 64; // MAX_CONTENT_TOKENS - RESERVED_TOKENS
    private const int PrefixBudgetWhenCut = 313; // (int)(448 * 0.7)
    private const int SuffixBudgetWhenCut = 134; // (int)(448 * 0.3)

    private readonly RegisteredLanguageScope language = new(
        new FakeLanguage(".pas", new[] { "program", "begin", "end", "var" }));

    public void Dispose() => language.Dispose();

    private static PromptBuilder CreateBuilder(FakeHttpMessageHandler handler, out HttpClient client)
    {
        client = new HttpClient(handler);
        return new PromptBuilder(client, "http://stub");
    }

    private static Task<PromptData?> BuildAsync(
        PromptBuilder builder, string prefix, string suffix, string? fileName, CancellationToken cancellationToken)
    {
        return builder.BuildPromptAsync(prefix + suffix, prefix.Length, fileName, cancellationToken);
    }

    [Fact]
    public void PromptData_ToString_WrapsPartsInFimMarkers()
    {
        var data = new PromptData("prefix", "suffix");
        Assert.Equal("<|fim_prefix|>prefix<|fim_suffix|>suffix<|fim_middle|>", data.ToString());
    }

    [Fact]
    public async Task BuildPromptAsync_ReturnsNull_WhenCleanedTextIsShorterThanMinimum()
    {
        var handler = new FakeHttpMessageHandler((_, _) => throw new InvalidOperationException("HTTP is not expected"));
        var builder = CreateBuilder(handler, out var client);
        using var _ = client;

        // 5 + 4 = 9 символов < MIN_CLEANED_SIZE (10); текст не каркасный
        Assert.Null(await BuildAsync(builder, "x := ", "1;", "test.pas", CancellationToken.None));
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task BuildPromptAsync_AcceptsTextAtMinimumLength()
    {
        var handler = new FakeHttpMessageHandler((_, _) => throw new InvalidOperationException("HTTP is not expected"));
        var builder = CreateBuilder(handler, out var client);
        using var _ = client;

        // 5 + 5 = 10 символов == MIN_CLEANED_SIZE, есть идентификатор x
        var result = await BuildAsync(builder, "begin", "x:=1;", "test.pas", CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal("begin", result!.Prefix);
        Assert.Equal("x:=1;", result.Suffix);
    }

    [Fact]
    public async Task BuildPromptAsync_ReturnsNull_WhenTextIsOnlyWhitespace()
    {
        var handler = new FakeHttpMessageHandler((_, _) => throw new InvalidOperationException("HTTP is not expected"));
        var builder = CreateBuilder(handler, out var client);
        using var _ = client;

        Assert.Null(await BuildAsync(builder, "   \n\n ", "\n  \n", "test.pas", CancellationToken.None));
    }

    [Fact]
    public async Task BuildPromptAsync_ReturnsNull_WhenProgramIsOnlyKeywordsAndPunctuation()
    {
        var handler = new FakeHttpMessageHandler((_, _) => throw new InvalidOperationException("HTTP is not expected"));
        var builder = CreateBuilder(handler, out var client);
        using var _ = client;

        // ровно MIN_CLEANED_SIZE символов, но только ключевые слова и пунктуация
        var result = await BuildAsync(builder, "begin\n", "end.", "test.pas", CancellationToken.None);

        Assert.Null(result);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task BuildPromptAsync_ReturnsNull_WhenSkeletonKeywordsDifferInCase_AndLanguageIsCaseInsensitive()
    {
        var handler = new FakeHttpMessageHandler((_, _) => throw new InvalidOperationException("HTTP is not expected"));
        var builder = CreateBuilder(handler, out var client);
        using var _ = client;

        var result = await BuildAsync(builder, "BEGIN\n", "END.", "test.pas", CancellationToken.None);

        Assert.Null(result);
    }

    [Fact]
    public async Task BuildPromptAsync_DoesNotReturnNull_WhenCommentContainsNonKeywordWords()
    {
        var handler = new FakeHttpMessageHandler((_, _) => throw new InvalidOperationException("HTTP is not expected"));
        var builder = CreateBuilder(handler, out var client);
        using var _ = client;

        var result = await BuildAsync(builder, 
            "begin\n// комментарий\n{ блок }\n(* ещё блок *)\n",
            "end.",
            "test.pas",
            CancellationToken.None);

        Assert.NotNull(result);
    }

    [Fact]
    public async Task BuildPromptAsync_ReturnsNull_WhenCommentContainsOnlyKeywords()
    {
        var handler = new FakeHttpMessageHandler((_, _) => throw new InvalidOperationException("HTTP is not expected"));
        var builder = CreateBuilder(handler, out var client);
        using var _ = client;

        var result = await BuildAsync(builder, 
            "begin\n// begin end\n",
            "end.",
            "test.pas",
            CancellationToken.None);

        Assert.Null(result);
    }

    [Fact]
    public async Task BuildPromptAsync_DoesNotReturnNull_WhenSuffixContainsIdentifier()
    {
        var handler = new FakeHttpMessageHandler((_, _) => throw new InvalidOperationException("HTTP is not expected"));
        var builder = CreateBuilder(handler, out var client);
        using var _ = client;

        // prefix — только ключевые слова, но в суффиксе есть идентификатор
        var result = await BuildAsync(builder, "begin\n", "x := 1;\nend.", "test.pas", CancellationToken.None);

        Assert.NotNull(result);
    }

    [Fact]
    public async Task BuildPromptAsync_ReturnsNull_WhenKeywordIsSplitBetweenPrefixAndSuffix()
    {
        var handler = new FakeHttpMessageHandler((_, _) => throw new InvalidOperationException("HTTP is not expected"));
        var builder = CreateBuilder(handler, out var client);
        using var _ = client;

        // "beg" + "in" = "begin", остальное — ключевые слова и пунктуация
        var result = await BuildAsync(builder, "beg", "in\nend.", "test.pas", CancellationToken.None);

        Assert.Null(result);
    }

    [Fact]
    public async Task BuildPromptAsync_DoesNotReturnNull_WhenProgramContainsIdentifier()
    {
        var handler = new FakeHttpMessageHandler((_, _) => throw new InvalidOperationException("HTTP is not expected"));
        var builder = CreateBuilder(handler, out var client);
        using var _ = client;

        var result = await BuildAsync(builder, "begin\n  x := 1;\n", "end.", "test.pas", CancellationToken.None);

        Assert.NotNull(result);
    }

    [Fact]
    public async Task BuildPromptAsync_DoesNotReturnNull_WhenProgramContainsOnlyStringLiteral()
    {
        var handler = new FakeHttpMessageHandler((_, _) => throw new InvalidOperationException("HTTP is not expected"));
        var builder = CreateBuilder(handler, out var client);
        using var _ = client;

        var result = await BuildAsync(builder, "begin\n  'begin end'\n", "end.", "test.pas", CancellationToken.None);

        Assert.NotNull(result);
    }

    [Fact]
    public async Task BuildPromptAsync_ReturnsNull_WhenCaretIsInsideLineComment()
    {
        var handler = new FakeHttpMessageHandler((_, _) => throw new InvalidOperationException("HTTP is not expected"));
        var builder = CreateBuilder(handler, out var client);
        using var _ = client;
        using var commentLanguage = new RegisteredLanguageScope(
            new FakeLanguage(
                ".cmt",
                new[] { "begin", "end" },
                getLexicalContent: (text, offset) => LexicalContent.LineComment));

        var result = await BuildAsync(builder, 
            "begin\n  x := 1; // комментарий",
            "\nend.",
            "test.cmt",
            CancellationToken.None);

        Assert.Null(result);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task BuildPromptAsync_ReturnsNull_WhenCaretIsInsideBlockComment()
    {
        var handler = new FakeHttpMessageHandler((_, _) => throw new InvalidOperationException("HTTP is not expected"));
        var builder = CreateBuilder(handler, out var client);
        using var _ = client;
        using var commentLanguage = new RegisteredLanguageScope(
            new FakeLanguage(
                ".cmt",
                new[] { "begin", "end" },
                getLexicalContent: (_, _) => LexicalContent.BlockComment));

        var result = await BuildAsync(builder, "begin\n{ x := 1;", "\nend.", "test.cmt", CancellationToken.None);

        Assert.Null(result);
    }

    [Fact]
    public async Task BuildPromptAsync_ReturnsNull_WhenCaretIsInsideStringLiteral()
    {
        var handler = new FakeHttpMessageHandler((_, _) => throw new InvalidOperationException("HTTP is not expected"));
        var builder = CreateBuilder(handler, out var client);
        using var _ = client;
        using var stringLanguage = new RegisteredLanguageScope(
            new FakeLanguage(
                ".str",
                new[] { "begin", "end" },
                getLexicalContent: (_, _) => LexicalContent.StringLiteral));

        var result = await BuildAsync(builder, 
            "begin\n  writeln('abc",
            "');\nend.",
            "test.str",
            CancellationToken.None);

        Assert.Null(result);
        Assert.Empty(handler.Requests);
    }

    [Theory]
    [InlineData(LexicalContent.Code)]
    [InlineData(LexicalContent.Directive)]
    public async Task BuildPromptAsync_DoesNotReturnNull_WhenCaretIsInCodeOrDirective(LexicalContent content)
    {
        var handler = new FakeHttpMessageHandler((_, _) => throw new InvalidOperationException("HTTP is not expected"));
        var builder = CreateBuilder(handler, out var client);
        using var _ = client;
        using var lexLanguage = new RegisteredLanguageScope(
            new FakeLanguage(".lex", new[] { "begin", "end" }, getLexicalContent: (_, _) => content));

        var result = await BuildAsync(builder, "begin\n  x := 1;", "\nend.", "test.lex", CancellationToken.None);

        Assert.NotNull(result);
    }

    [Fact]
    public async Task BuildPromptAsync_CleansLinesAndPreservesLastPrefixLine()
    {
        var handler = new FakeHttpMessageHandler((_, _) => throw new InvalidOperationException("HTTP is not expected"));
        var builder = CreateBuilder(handler, out var client);
        using var _ = client;

        var prefix = "program p;   \n\n   \nbegin  \n  x := 1;  ";
        var suffix = "  end.  ;   \n\n  z := 0;   ";

        var result = await BuildAsync(builder, prefix, suffix, "test.pas", CancellationToken.None);

        Assert.NotNull(result);
        // Пустые строки и хвостовые пробелы вычищены, последняя строка префикса
        // (где стоит курсор) сохранена как есть.
        Assert.Equal("program p;\nbegin\n  x := 1;  ", result!.Prefix);
        // Первая строка суффикса сохранена как есть, пустая строка вычищена.
        Assert.Equal("  end.  ;   \n  z := 0;", result.Suffix);
    }

    [Fact]
    public async Task BuildPromptAsync_HandlesCrlfLineEndings()
    {
        var handler = new FakeHttpMessageHandler((_, _) => throw new InvalidOperationException("HTTP is not expected"));
        var builder = CreateBuilder(handler, out var client);
        using var _ = client;

        var result = await BuildAsync(builder, 
            "begin\r\n  x := 1;  \r\n  y := 2;\r",
            "\r\nend.",
            "test.pas",
            CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal("begin\n  x := 1;\n  y := 2;", result!.Prefix);
        Assert.Equal("\nend.", result.Suffix);
        Assert.DoesNotContain('\r', result.ToString());
    }

    [Fact]
    public async Task BuildPromptAsync_TrimsLeadingPrefixWhitespaceAndTrailingSuffixWhitespace()
    {
        var handler = new FakeHttpMessageHandler((_, _) => throw new InvalidOperationException("HTTP is not expected"));
        var builder = CreateBuilder(handler, out var client);
        using var _ = client;

        var result = await BuildAsync(builder, 
            "\n\n   program p;\nbegin\nend.",
            "  end.   \n\n\n",
            "test.pas",
            CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal("program p;\nbegin\nend.", result!.Prefix);
        Assert.Equal("  end.", result.Suffix);
    }

    [Fact]
    public async Task BuildPromptAsync_DoesNotCallTokenizer_WhenCharCountFitsBudget()
    {
        var handler = new FakeHttpMessageHandler((_, _) => throw new InvalidOperationException("HTTP is not expected"));
        var builder = CreateBuilder(handler, out var client);
        using var _ = client;

        var prefix = new string('a', 200);
        var suffix = new string('b', CharBudget - 200);

        var result = await BuildAsync(builder, prefix, suffix, "test.pas", CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal(prefix, result!.Prefix);
        Assert.Equal(suffix, result.Suffix);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task BuildPromptAsync_CallsTokenizer_WhenCharCountExceedsBudget_ButTokenCountFits()
    {
        var handler = new FakeHttpMessageHandler((request, _) =>
            request.RequestUri!.AbsolutePath == "/tokenize"
                ? FakeHttpMessageHandler.Json("{\"tokens\":[1,2,3,4,5]}")
                : throw new InvalidOperationException("detokenize is not expected"));
        var builder = CreateBuilder(handler, out var client);
        using var _ = client;

        var prefix = new string('a', 300);
        var suffix = new string('b', 200); // 500 символов > 448, но токенов всего 5 + 5

        var result = await BuildAsync(builder, prefix, suffix, "test.pas", CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal(prefix, result!.Prefix);
        Assert.Equal(suffix, result.Suffix);
        Assert.Equal(2, handler.Requests.Count(r => r.Path == "/tokenize"));
        Assert.DoesNotContain(handler.Requests, r => r.Path == "/detokenize");
    }

    [Fact]
    public async Task BuildPromptAsync_TrimsPrefixFromEndAndSuffixFromStart_WhenOverTokenBudget()
    {
        var handler = new FakeHttpMessageHandler(FakeTokenizer.Respond);
        var builder = CreateBuilder(handler, out var client);
        using var _ = client;

        var prefix = new string('a', 400);
        var suffix = new string('b', 300);

        var result = await BuildAsync(builder, prefix, suffix, "test.pas", CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal(new string('a', PrefixBudgetWhenCut), result!.Prefix);
        Assert.Equal(new string('b', SuffixBudgetWhenCut), result.Suffix);

        var tokenizeRequests = handler.Requests.Where(r => r.Path == "/tokenize").ToList();
        Assert.Equal(2, tokenizeRequests.Count);
        Assert.Contains(tokenizeRequests, r => FakeTokenizer.ParseStringProperty(r.Body, "content") == prefix);
        Assert.Contains(tokenizeRequests, r => FakeTokenizer.ParseStringProperty(r.Body, "content") == suffix);
        Assert.Equal(2, handler.Requests.Count(r => r.Path == "/detokenize"));

        // В /detokenize уходят именно урезанные срезы токенов.
        var detokenized = handler.Requests
            .Where(r => r.Path == "/detokenize")
            .Select(r => JsonDocument.Parse(r.Body).RootElement.GetProperty("tokens").GetArrayLength())
            .ToList();
        Assert.Contains(detokenized, len => len == PrefixBudgetWhenCut);
        Assert.Contains(detokenized, len => len == SuffixBudgetWhenCut);
    }

    [Fact]
    public async Task BuildPromptAsync_KeepsOriginalText_WhenTokenizerFails()
    {
        var handler = new FakeHttpMessageHandler((_, _) =>
            FakeHttpMessageHandler.Json("{}", HttpStatusCode.InternalServerError));
        var builder = CreateBuilder(handler, out var client);
        using var _ = client;

        var prefix = new string('a', 400);
        var suffix = new string('b', 300);

        var result = await BuildAsync(builder, prefix, suffix, "test.pas", CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal(prefix, result!.Prefix);
        Assert.Equal(suffix, result.Suffix);
    }

    [Fact]
    public async Task BuildPromptAsync_PropagatesCancellation_FromTokenizer()
    {
        var handler = new FakeHttpMessageHandler((_, _) => throw new InvalidOperationException("HTTP is not expected"));
        var builder = CreateBuilder(handler, out var client);
        using var _ = client;
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            BuildAsync(builder, new string('a', 400), new string('b', 300), "test.pas", cts.Token));
    }
}
