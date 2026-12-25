using FullLineCompletionLspPlugin;
using Xunit;

namespace FullLineCompletion.Tests;

public class SyntaxCompletionFilterTests
{
    private static bool Accepts(string prefix, string suffix, string completion)
    {
        int line = 0;
        int lineStart = 0;
        for (int i = 0; i < prefix.Length; i++)
        {
            if (prefix[i] == '\n')
            {
                line++;
                lineStart = i + 1;
            }
        }

        using var filter = new SyntaxCompletionFilter(
            prefix + suffix, prefix.Length, line, prefix.Length - lineStart);
        return filter.IsAcceptable(completion);
    }

    [Fact]
    public void AcceptsValidCompletion_InCleanProgram()
    {
        Assert.True(Accepts("begin\n  x := 1;\n  ", "\nend.", "y := 2;"));
    }

    [Fact]
    public void RejectsCompletion_ThatAddsSyntaxError()
    {
        Assert.False(Accepts("begin\n  x := 1;\n  ", "\nend.", "y := ;"));
    }

    [Fact]
    public void AcceptsValidCompletion_WhenBaselineAlreadyHasErrorAbove()
    {
        Assert.True(Accepts("begin\n  x := );\n  ", "\nend.", "y := 2;"));
        Assert.True(Accepts("begin\n  x := ;\n  ", "\nend.", "y := 2;"));
    }

    [Fact]
    public void RejectsBrokenCompletion_WhenBaselineAlreadyHasErrorAbove()
    {
        Assert.False(Accepts("begin\n  x := );\n  ", "\nend.", "y := ;"));
        Assert.False(Accepts("begin\n  x := ;\n  ", "\nend.", "y := ;"));
    }

    [Fact]
    public void RejectsCompletion_ThatAddsMissingNodeOutsideInsertedRange()
    {
        // Незакрытый begin даёт MISSING end в конце файла, вне добавленного диапазона.
        Assert.False(Accepts("begin\n  x := 1;\n  ", "\nend.", "if x then begin"));
    }

    [Fact]
    public void AcceptsValidCompletion_WhenBaselineHasMissingNodeAtFileEnd()
    {
        // MISSING end уже был в исходнике и просто сдвинулся после вставки.
        Assert.True(Accepts("begin\n  if x then begin\n  ", "\nend.", "y := 2;"));
    }

    [Fact]
    public void AcceptsCompletion_ThatFixesExistingIncompleteLine()
    {
        Assert.True(Accepts("begin\n  x := ", "\nend.", "1;"));
    }

    [Fact]
    public void AcceptsValidCompletion_InsideBrokenProgramWithoutEnd()
    {
        Assert.True(Accepts("begin\n  x := 1;\n  ", "", "y := 2;"));
    }

    [Fact]
    public void RejectsBrokenCompletion_WhenErrorIsMergedIntoExistingErrorNode()
    {
        // В обоих случаях ровно один ERROR-узел (количество не выросло):
        // recovery-парсер втянул новые токены в существующий ERROR.
        Assert.False(Accepts("begin\n  x := 1;\n  ", "", "if x then begin"));
        Assert.False(Accepts("begin\n  x := 1;\n  ", "", "y := ;"));
    }

    [Fact]
    public void HandlesNonAsciiColumnsInIncrementalEdit()
    {
        const string prefix = "begin\n  s := 'привет'; x := 1;\n  ";
        Assert.True(Accepts(prefix, "\nend.", "y := 2;"));
        Assert.False(Accepts(prefix, "\nend.", "y := ;"));
    }

    [Fact]
    public void HandlesCrlfLineEndingsInIncrementalEdit()
    {
        const string prefix = "begin\r\n  x := 1;\r\n  ";
        Assert.True(Accepts(prefix, "\r\nend.", "y := 2;"));
        Assert.False(Accepts(prefix, "\r\nend.", "y := ;"));
    }

    [Fact]
    public void HandlesMultilineCompletionInIncrementalEdit()
    {
        Assert.True(Accepts("begin\n  ", "\nend.", "x := 1;\ny := 2;"));
        Assert.False(Accepts("begin\n  ", "\nend.", "x := 1;\ny := ;"));
    }

    [Fact]
    public void RejectsCompletion_WhenErrorCountIsSameButSpansChanged()
    {
        // В baseline два ERROR внутри битой секции var. Кандидат не увеличивает
        // число ошибок, но из-за дублирования ": integer;" ошибки переезжают
        // в другое место — сравнение одних только счётчиков такой вариант пропускает.
        const string prefix = "program P;\nvar ";
        const string suffix = ": integer;\nbegin\nend.";

        Assert.True(Accepts(prefix, suffix, "x"));
        Assert.False(Accepts(prefix, suffix, "a,b: integer;"));
        Assert.False(Accepts(prefix, suffix, "a,b: real;"));
    }

    [Fact]
    public void AcceptsValidCompletion_WhenMidlineFixesBrokenVarDeclaration()
    {
        // Курсор после "var ", суффикс уже содержит ": integer;": корректный
        // кандидат "x" дописывает имя переменной и убирает обе старые ошибки.
        Assert.True(Accepts("program P;\nvar ", ": integer;\nbegin\nend.", "x"));
    }

    [Fact]
    public void AcceptsValidCompletion_WhenExistingMissingAtInsertionPointMoves()
    {
        // MISSING id в baseline стоит в точке курсора; после корректной вставки
        // он сдвигается на длину completion и должен считаться старой ошибкой.
        Assert.True(Accepts("program P;\nuses ", ";\nbegin\nend.", "System"));
    }
}
