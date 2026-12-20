using System.Text.Json;
using FullLineCompletion.Tests.TestSupport;
using Xunit;

namespace FullLineCompletion.Tests.Setup;

public class SetupConfigTests
{
    [Fact]
    public void TryRead_ReturnsNull_WhenFileDoesNotExist()
    {
        using var dir = new TempDirectory();

        Assert.Null(global::SetupConfig.TryRead(Path.Combine(dir.Path, "fullline-setup.json")));
    }

    [Fact]
    public void TryRead_ReturnsNull_WhenFileIsNotValidJson()
    {
        using var dir = new TempDirectory();
        var path = Path.Combine(dir.Path, "fullline-setup.json");
        File.WriteAllText(path, "{ broken");

        Assert.Null(global::SetupConfig.TryRead(path));
    }

    [Fact]
    public void TryRead_RoundTripsAllFields()
    {
        using var dir = new TempDirectory();
        var path = Path.Combine(dir.Path, "fullline-setup.json");
        var config = new global::SetupConfig
        {
            SchemaVersion = 2,
            ToolVersion = "1.2.3",
            Os = "Windows 11",
            Arch = "X64",
            DeviceClass = "Cuda",
            DeviceName = "NVIDIA GeForce RTX 4070",
            LlamaTag = "b9999",
            Asset = "llama-b9999-bin-win-cuda-12.4-x64.zip",
            InstallDir = "/install",
            ServerPath = "/install/llama-server.exe",
            ModelPath = "/install/model.gguf",
            ModelUrl = "https://example.test/model.gguf",
            ModelRevision = "rev-1",
            ModelSizeBytes = 123456789,
            ModelSha256 = "abc123",
            ServerArgs = new[] { "--host", "127.0.0.1", "--port", "8080" }
        };
        File.WriteAllText(path, JsonSerializer.Serialize(config));

        var read = global::SetupConfig.TryRead(path);

        Assert.NotNull(read);
        Assert.Equal(2, read!.SchemaVersion);
        Assert.Equal("1.2.3", read.ToolVersion);
        Assert.Equal("Cuda", read.DeviceClass);
        Assert.Equal("NVIDIA GeForce RTX 4070", read.DeviceName);
        Assert.Equal("b9999", read.LlamaTag);
        Assert.Equal("llama-b9999-bin-win-cuda-12.4-x64.zip", read.Asset);
        Assert.Equal("/install", read.InstallDir);
        Assert.Equal("/install/llama-server.exe", read.ServerPath);
        Assert.Equal("/install/model.gguf", read.ModelPath);
        Assert.Equal("https://example.test/model.gguf", read.ModelUrl);
        Assert.Equal("rev-1", read.ModelRevision);
        Assert.Equal(123456789, read.ModelSizeBytes);
        Assert.Equal("abc123", read.ModelSha256);
        Assert.Equal(new[] { "--host", "127.0.0.1", "--port", "8080" }, read.ServerArgs);
    }

    [Fact]
    public void SetupConfig_IsReadableByPlugin()
    {
        // Паспорт установки — единый контракт: плагин сериализует/читает те же
        // имена полей (PascalCase), что и установщик.
        using var dir = new TempDirectory();
        var path = Path.Combine(dir.Path, "fullline-setup.json");
        var config = new global::SetupConfig
        {
            InstallDir = dir.Path,
            ServerPath = "/install/llama-server",
            ModelPath = "/install/model.gguf",
            ServerArgs = new[] { "--host", "127.0.0.1", "--port", "8080" }
        };
        File.WriteAllText(path, JsonSerializer.Serialize(config));

        var pluginConfig = JsonSerializer.Deserialize<FullLineCompletionLspPlugin.LlamaServerManager.SetupConfig>(
            File.ReadAllText(path));

        Assert.NotNull(pluginConfig);
        Assert.Equal(dir.Path, pluginConfig!.InstallDir);
        Assert.Equal("/install/llama-server", pluginConfig.ServerPath);
        Assert.Equal("/install/model.gguf", pluginConfig.ModelPath);
        Assert.Equal(new[] { "--host", "127.0.0.1", "--port", "8080" }, pluginConfig.ServerArgs);
    }
}
