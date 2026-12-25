using FullLineCompletionLspPlugin;
using Xunit;

namespace FullLineCompletion.Tests;

public class SuffixOverlapTrimmerTests
{
    [Theory]
    [InlineData("x=0 then", " then\n    writeln('ok');\nend.", "x=0")]
    [InlineData("x=1 then", " then\n    writeln('ok');\nend.", "x=1")]
    [InlineData("1;", ";\nend.", "1")]
    [InlineData("10;", ";\nend.", "10")]
    [InlineData("x: integer);", ");\nbegin\nend;", "x: integer")]
    [InlineData("System;", ";\nbegin\nend.", "System")]
    [InlineData("a,b: integer;", ": integer;\nbegin\nend.", "a,b")]
    public void Trim_RemovesTrailingSuffixDuplicate(string completion, string suffix, string expected)
    {
        Assert.Equal(expected, SuffixOverlapTrimmer.Trim(completion, suffix));
    }

    [Theory]
    [InlineData("a + b;", "\nend.")]
    [InlineData("x := 1;", "\nend.")]
    [InlineData("10", "];\nend.")]
    [InlineData("a,b: real;", ": integer;\nbegin\nend.")]
    public void Trim_KeepsCompletionWithoutOverlap(string completion, string suffix)
    {
        Assert.Equal(completion, SuffixOverlapTrimmer.Trim(completion, suffix));
    }

    [Theory]
    [InlineData("variable", "able: integer;")]
    [InlineData("myThen", "Then;")]
    [InlineData("x1", "123;")]
    public void Trim_DoesNotCutInsideIdentifierOrNumber(string completion, string suffix)
    {
        Assert.Equal(completion, SuffixOverlapTrimmer.Trim(completion, suffix));
    }

    [Theory]
    [InlineData("then", "then\nend.")]
    [InlineData("x", "x: integer;")]
    public void Trim_ReturnsEmpty_WhenCompletionRepeatsStartOfSuffix(string completion, string suffix)
    {
        Assert.Equal(string.Empty, SuffixOverlapTrimmer.Trim(completion, suffix));
    }

    [Theory]
    [InlineData("Print(1); Print(1);", "\nend.")]
    [InlineData("Print(1); Print(1);", "Print(1);\nend.")]
    [InlineData("Print(1);", " Print(1);\nend.")]
    public void Trim_KeepsLegitimateRepeatedStatements(string completion, string suffix)
    {
        Assert.Equal(completion, SuffixOverlapTrimmer.Trim(completion, suffix));
    }

    [Fact]
    public void Trim_ReturnsEmpty_WhenCompletionIsExactSuffixPrefix()
    {
        // Вставка `Print(1);` перед уже стоящим `Print(1);` дала бы дубль
        // без пробела; провайдер пропускает такой пустой результат.
        Assert.Equal(string.Empty, SuffixOverlapTrimmer.Trim("Print(1);", "Print(1);\nend."));
    }
}
