using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using FullLineCompletionLspPlugin;
using FullLineCompletion.Tests.TestSupport;
using Xunit;

namespace FullLineCompletion.Tests;

public class LlamaServerManagerTests
{
    private static void WriteSetupConfig(string installDir, LlamaServerManager.SetupConfig config)
    {
        Directory.CreateDirectory(installDir);
        File.WriteAllText(
            Path.Combine(installDir, "fullline-setup.json"),
            JsonSerializer.Serialize(config));
    }

    private static string ImmediateExitExecutable()
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            return Path.Combine(Environment.SystemDirectory, "where.exe");
        // Есть и в Linux, и в macOS.
        return File.Exists("/usr/bin/true") ? "/usr/bin/true" : "/bin/true";
    }

    [Fact]
    public async Task Ready_ReturnsTrimmedExternalUrl_WhenUrlEnvironmentVariableIsSet()
    {
        using var env = new EnvironmentScope();
        env.Set(LlamaServerManager.UrlEnvironmentVariable, "http://127.0.0.1:9123/");
        using var manager = LlamaServerManager.StartNew();

        Assert.Equal("http://127.0.0.1:9123", await manager.Ready);
    }

    [Fact]
    public async Task Ready_ReturnsEmpty_WhenConfigFileIsMissing()
    {
        using var env = new EnvironmentScope();
        using var dir = new TempDirectory();
        env.Set(LlamaServerManager.UrlEnvironmentVariable, null);
        env.Set(LlamaServerManager.DirEnvironmentVariable, dir.Path);
        using var manager = LlamaServerManager.StartNew();

        Assert.Equal(string.Empty, await manager.Ready);
    }

    [Fact]
    public async Task Ready_ReturnsEmpty_WhenConfigIsMalformedJson()
    {
        using var env = new EnvironmentScope();
        using var dir = new TempDirectory();
        File.WriteAllText(Path.Combine(dir.Path, "fullline-setup.json"), "{ not json");
        env.Set(LlamaServerManager.UrlEnvironmentVariable, null);
        env.Set(LlamaServerManager.DirEnvironmentVariable, dir.Path);
        using var manager = LlamaServerManager.StartNew();

        Assert.Equal(string.Empty, await manager.Ready);
    }

    [Fact]
    public async Task Ready_ReturnsEmpty_WhenServerPathIsEmpty()
    {
        using var env = new EnvironmentScope();
        using var dir = new TempDirectory();
        WriteSetupConfig(dir.Path, new LlamaServerManager.SetupConfig { InstallDir = dir.Path, ServerPath = string.Empty });
        env.Set(LlamaServerManager.UrlEnvironmentVariable, null);
        env.Set(LlamaServerManager.DirEnvironmentVariable, dir.Path);
        using var manager = LlamaServerManager.StartNew();

        Assert.Equal(string.Empty, await manager.Ready);
    }

    [Fact]
    public async Task Ready_ReturnsEmpty_WhenServerExecutableDoesNotExist()
    {
        using var env = new EnvironmentScope();
        using var dir = new TempDirectory();
        WriteSetupConfig(dir.Path, new LlamaServerManager.SetupConfig
        {
            InstallDir = dir.Path,
            ServerPath = Path.Combine(dir.Path, "missing-llama-server.exe")
        });
        env.Set(LlamaServerManager.UrlEnvironmentVariable, null);
        env.Set(LlamaServerManager.DirEnvironmentVariable, dir.Path);
        using var manager = LlamaServerManager.StartNew();

        Assert.Equal(string.Empty, await manager.Ready);
        Assert.False(File.Exists(Path.Combine(dir.Path, LlamaServerManager.StateFileName)));
    }

    [Fact]
    public async Task Launch_WhenServerProcessExitsImmediately_ReturnsEmpty_WritesStateAndCleansItOnStop()
    {
        using var env = new EnvironmentScope();
        using var dir = new TempDirectory();
        var serverPath = ImmediateExitExecutable();
        WriteSetupConfig(dir.Path, new LlamaServerManager.SetupConfig
        {
            InstallDir = dir.Path,
            ServerPath = serverPath,
            ModelPath = Path.Combine(dir.Path, "model.gguf"),
            ServerArgs = new[] { "--host", "127.0.0.1", "--port", "8080" }
        });
        env.Set(LlamaServerManager.UrlEnvironmentVariable, null);
        env.Set(LlamaServerManager.DirEnvironmentVariable, dir.Path);

        var manager = LlamaServerManager.StartNew();
        using (manager)
        {
            Assert.Equal(string.Empty, await manager.Ready);

            var statePath = Path.Combine(dir.Path, LlamaServerManager.StateFileName);
            Assert.True(File.Exists(statePath));

            using var state = JsonDocument.Parse(File.ReadAllText(statePath));
            Assert.True(state.RootElement.GetProperty("Pid").GetInt32() > 0);
            Assert.InRange(state.RootElement.GetProperty("Port").GetInt32(), 1, 65535);
            Assert.Equal(serverPath, state.RootElement.GetProperty("ServerPath").GetString());
            Assert.True(state.RootElement.TryGetProperty("StartedAtUtc", out _));
        }

        Assert.False(File.Exists(Path.Combine(dir.Path, LlamaServerManager.StateFileName)));
    }

    [Fact]
    public async Task Launch_DoesNotKillUnrelatedProcessFromStaleStateFile()
    {
        using var env = new EnvironmentScope();
        using var dir = new TempDirectory();
        // В state-файле — pid текущего тестового процесса: его имя не содержит "llama",
        // поэтому менеджер обязан оставить его в живых.
        File.WriteAllText(
            Path.Combine(dir.Path, LlamaServerManager.StateFileName),
            JsonSerializer.Serialize(new { Pid = Environment.ProcessId, Port = 8080, ServerPath = "llama-server.exe" }));
        WriteSetupConfig(dir.Path, new LlamaServerManager.SetupConfig
        {
            InstallDir = dir.Path,
            ServerPath = ImmediateExitExecutable(),
            ModelPath = Path.Combine(dir.Path, "model.gguf")
        });
        env.Set(LlamaServerManager.UrlEnvironmentVariable, null);
        env.Set(LlamaServerManager.DirEnvironmentVariable, dir.Path);

        using var manager = LlamaServerManager.StartNew();
        Assert.Equal(string.Empty, await manager.Ready);

        using var current = Process.GetCurrentProcess();
        Assert.False(current.HasExited);

        using var state = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir.Path, LlamaServerManager.StateFileName)));
        Assert.NotEqual(Environment.ProcessId, state.RootElement.GetProperty("Pid").GetInt32());
    }

    [Fact]
    public async Task Dispose_IsIdempotent_ForExternalServer()
    {
        using var env = new EnvironmentScope();
        env.Set(LlamaServerManager.UrlEnvironmentVariable, "http://127.0.0.1:9123");
        var manager = LlamaServerManager.StartNew();
        Assert.Equal("http://127.0.0.1:9123", await manager.Ready);

        manager.Dispose();
        manager.Dispose();
        manager.Stop();
    }

    [Fact]
    public void BuildServerArguments_UsesTunedDefaultsAndModelPath_WhenModelIsConfigured()
    {
        var config = new LlamaServerManager.SetupConfig { ModelPath = "/models/qwen.gguf" };

        var args = LlamaServerManager.BuildServerArguments(config, 4321);

        Assert.Equal(new[]
        {
            "--model", "/models/qwen.gguf",
            "--host", "127.0.0.1",
            "--port", "4321",
            "--parallel", "4",
            "--ctx-size", "3072",
            "--no-kv-unified",
            "--cache-ram", "64",
            "--threads", "4",
            "--threads-batch", "6",
            "--flash-attn", "on",
            "-ngl", "99"
        }, args);
    }

    [Fact]
    public void BuildServerArguments_UsesConfigArgsWithFreePort_WhenModelPathIsEmpty()
    {
        var config = new LlamaServerManager.SetupConfig
        {
            ModelPath = string.Empty,
            ServerArgs = new[] { "--host", "127.0.0.1", "--port", "8080" }
        };

        var args = LlamaServerManager.BuildServerArguments(config, 5555);

        Assert.Equal(new[] { "--host", "127.0.0.1", "--port", "5555" }, args);
    }

    [Fact]
    public void BuildServerArguments_OnlyAppendsPort_WhenModelPathAndServerArgsAreEmpty()
    {
        var config = new LlamaServerManager.SetupConfig { ModelPath = null, ServerArgs = null };

        var args = LlamaServerManager.BuildServerArguments(config, 7777);

        Assert.Equal(new[] { "--port", "7777" }, args);
    }

    [Fact]
    public void ApplyPort_ReplacesExistingPortAndKeepsOtherArguments()
    {
        var args = LlamaServerManager.ApplyPort(
            new[] { "--model", "m.gguf", "--port", "8080", "--parallel", "1" }, 9999);

        Assert.Equal(new[] { "--model", "m.gguf", "--port", "9999", "--parallel", "1" }, args);
    }

    [Fact]
    public void ApplyPort_AppendsPort_WhenPortArgumentIsMissing()
    {
        var args = LlamaServerManager.ApplyPort(new[] { "--model", "m.gguf" }, 9999);

        Assert.Equal(new[] { "--model", "m.gguf", "--port", "9999" }, args);
    }

    [Theory]
    [InlineData("llama-server.exe", "llama-server.exe")]
    [InlineData("/opt/llama.cpp/llama-server", "/opt/llama.cpp/llama-server")]
    [InlineData("--model", "--model")]
    [InlineData("C:\\Program Files\\llama.cpp\\llama-server.exe", "\"C:\\Program Files\\llama.cpp\\llama-server.exe\"")]
    [InlineData("/home/user/my models/qwen.gguf", "\"/home/user/my models/qwen.gguf\"")]
    public void Quote_WrapsArgumentsWithWhitespaceInQuotes(string input, string expected)
    {
        Assert.Equal(expected, LlamaServerManager.Quote(input));
    }
}
