namespace FullLineCompletion.Tests.TestSupport;

/// <summary>Временно меняет переменные окружения процесса и восстанавливает их при Dispose.</summary>
internal sealed class EnvironmentScope : IDisposable
{
    private readonly List<(string Name, string? OldValue)> saved = new();

    public EnvironmentScope Set(string name, string? value)
    {
        saved.Add((name, Environment.GetEnvironmentVariable(name)));
        Environment.SetEnvironmentVariable(name, value);
        return this;
    }

    public void Dispose()
    {
        for (int index = saved.Count - 1; index >= 0; index--)
            Environment.SetEnvironmentVariable(saved[index].Name, saved[index].OldValue);
    }
}
