using System.IO;
using System.Text;

namespace FullLineCompletion.Tests.TestSupport;

/// <summary>Перехватывает Console.Out и Console.Error на время теста.</summary>
internal sealed class ConsoleScope : IDisposable
{
    private readonly TextWriter originalOut = Console.Out;
    private readonly TextWriter originalError = Console.Error;
    private readonly StringWriter output = new();
    private readonly StringWriter error = new();

    public ConsoleScope()
    {
        Console.SetOut(output);
        Console.SetError(error);
    }

    public string Output => output.ToString();

    public string Error => error.ToString();

    public static string[] Lines(string text) =>
        text.Replace("\r\n", "\n").Split('\n', StringSplitOptions.RemoveEmptyEntries);

    public void Dispose()
    {
        Console.SetOut(originalOut);
        Console.SetError(originalError);
        output.Dispose();
        error.Dispose();
    }
}
