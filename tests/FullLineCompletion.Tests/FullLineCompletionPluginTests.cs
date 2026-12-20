using FullLineCompletionLspPlugin;
using FullLineCompletion.Tests.TestSupport;
using PascalABCCompiler.Contracts.CodeCompletion;
using PascalABCNet.LanguageServer.PluginApi;
using Xunit;

namespace FullLineCompletion.Tests;

public class FullLineCompletionPluginTests
{
    private sealed class RecordingPluginContext : ILanguageServerPluginContext
    {
        public List<IInlineCompletionProvider> Providers { get; } = new();

        public void RegisterInlineCompletionProvider(IInlineCompletionProvider provider) => Providers.Add(provider);
    }

    [Fact]
    public void Name_IsStablePluginName()
    {
        Assert.Equal("PascalABC.NET Full Line Completion", new FullLineCompletionPlugin().Name);
    }

    [Fact]
    public void Initialize_RegistersSingleEnabledProvider()
    {
        using var env = new EnvironmentScope();
        // Внешний сервер: менеджер не будет ничего запускать из LocalAppData.
        env.Set(LlamaServerManager.UrlEnvironmentVariable, "http://127.0.0.1:9");
        var context = new RecordingPluginContext();

        new FullLineCompletionPlugin().Initialize(context);

        var provider = Assert.Single(context.Providers);
        Assert.IsType<FullLineCompletionProvider>(provider);
        Assert.True(provider.IsEnabled);
    }
}
