using FullLineCompletionSetup;
using FullLineCompletion.Tests.TestSupport;
using Xunit;

namespace FullLineCompletion.Tests.Setup;

public class OptionsTests
{
    [Fact]
    public void Parse_WithNoArguments_ReturnsDefaults()
    {
        var options = global::Options.Parse(Array.Empty<string>());

        Assert.NotNull(options);
        Assert.Equal(DeviceClass.Auto, options!.Device);
        Assert.EndsWith(Path.Combine("PascalABC.NET", "llama.cpp"), options.InstallDir);
        Assert.Null(options.ModelUrl);
        Assert.Null(options.ModelFile);
        Assert.Null(options.ModelName);
        Assert.Null(options.ModelRevision);
        Assert.False(options.NoModel);
        Assert.False(options.DryRun);
        Assert.False(options.Quiet);
        Assert.False(options.ProgressJson);
        Assert.False(options.CancellationToken.IsCancellationRequested);
    }

    [Fact]
    public void Parse_ParsesAllDocumentedOptions()
    {
        var args = new[]
        {
            "--dir", "/tmp/install",
            "--device", "vulkan",
            "--model-url", "https://example.test/model.gguf",
            "--model-file", "/tmp/local.gguf",
            "--model-name", "custom.gguf",
            "--model-revision", "abc123",
            "--no-model",
            "--dry-run",
            "--quiet",
            "--progress", "json"
        };

        var options = global::Options.Parse(args);

        Assert.NotNull(options);
        Assert.Equal("/tmp/install", options!.InstallDir);
        Assert.Equal(DeviceClass.Vulkan, options.Device);
        Assert.Equal("https://example.test/model.gguf", options.ModelUrl);
        Assert.Equal("/tmp/local.gguf", options.ModelFile);
        Assert.Equal("custom.gguf", options.ModelName);
        Assert.Equal("abc123", options.ModelRevision);
        Assert.True(options.NoModel);
        Assert.True(options.DryRun);
        Assert.True(options.Quiet);
        Assert.True(options.ProgressJson);
    }

    [Theory]
    [InlineData("auto", DeviceClass.Auto)]
    [InlineData("discretegpu", DeviceClass.DiscreteGpu)]
    [InlineData("integratedgpu", DeviceClass.IntegratedGpu)]
    [InlineData("cpu", DeviceClass.Cpu)]
    [InlineData("vulkan", DeviceClass.Vulkan)]
    [InlineData("cuda", DeviceClass.Cuda)]
    [InlineData("metal", DeviceClass.Metal)]
    [InlineData("CPU", DeviceClass.Cpu)]
    [InlineData("Metal", DeviceClass.Metal)]
    public void Parse_AcceptsDeviceClassCaseInsensitively(string value, DeviceClass expected)
    {
        var options = global::Options.Parse(new[] { "--device", value });

        Assert.NotNull(options);
        Assert.Equal(expected, options!.Device);
    }

    [Fact]
    public void Parse_Throws_ForUnknownDeviceClass()
    {
        using var console = new ConsoleScope();

        Assert.ThrowsAny<ArgumentException>(() => global::Options.Parse(new[] { "--device", "quantum" }));
    }

    public static IEnumerable<object[]> InvalidArguments => new[]
    {
        new object[] { new[] { "--unknown" } },
        new object[] { new[] { "--dir" } },
        new object[] { new[] { "--device" } },
        new object[] { new[] { "--model-url" } },
        new object[] { new[] { "--progress", "xml" } },
        new object[] { new[] { "--progress" } },
        new object[] { new[] { "--help" } },
        new object[] { new[] { "-h" } }
    };

    [Theory]
    [MemberData(nameof(InvalidArguments))]
    public void Parse_ReturnsNull_ForUnknownArgumentsAndHelp(string[] args)
    {
        using var console = new ConsoleScope();

        var options = global::Options.Parse(args);

        Assert.Null(options);
        var error = console.Error;
        if (args[0] is not ("--help" or "-h"))
            Assert.Contains("Unknown argument", error);
    }

    [Fact]
    public void Parse_ReportsUnknownArgumentAndHelpToConsole()
    {
        using var console = new ConsoleScope();

        Assert.Null(global::Options.Parse(new[] { "--bogus" }));

        Assert.Contains("Unknown argument: --bogus", console.Error);
        Assert.Contains("Usage:", console.Output);
        Assert.Contains("--progress json", console.Output);
    }
}
