using System.Runtime.InteropServices;
using FullLineCompletionSetup;
using Xunit;

namespace FullLineCompletion.Tests.Setup;

public class LlamaReleaseTests
{
    private const string Tag = "b9999";

    private static readonly string[] StandardAssets =
    {
        $"llama-{Tag}-bin-win-cuda-12.4-x64.zip",
        $"llama-{Tag}-bin-win-vulkan-x64.zip",
        $"llama-{Tag}-bin-win-cpu-x64.zip",
        $"llama-{Tag}-bin-ubuntu-vulkan-x64.tar.gz",
        $"llama-{Tag}-bin-ubuntu-cuda-12.8-x64.tar.gz",
        $"llama-{Tag}-bin-ubuntu-x64.tar.gz",
        $"llama-{Tag}-bin-macos-arm64.tar.gz",
        $"llama-{Tag}-bin-macos-x64.tar.gz",
        $"cudart-llama-bin-win-cuda-12.4-x64.zip"
    };

    private static readonly bool IsWindows = RuntimeInformation.IsOSPlatform(OSPlatform.Windows);
    private static readonly bool IsLinux = RuntimeInformation.IsOSPlatform(OSPlatform.Linux);
    private static readonly bool IsMac = RuntimeInformation.IsOSPlatform(OSPlatform.OSX);
    private static readonly string Arch =
        RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "arm64" : "x64";

    private static LlamaRelease CreateRelease(params string[] assets) =>
        new(Tag, assets.Length == 0 ? StandardAssets : assets);

    [Fact]
    public void AssetUrl_PointsAtGitHubReleaseDownload()
    {
        var release = CreateRelease();

        Assert.Equal(
            $"https://github.com/ggml-org/llama.cpp/releases/download/{Tag}/llama-{Tag}-bin-win-cpu-x64.zip",
            release.AssetUrl($"llama-{Tag}-bin-win-cpu-x64.zip"));
    }

    [Fact]
    public void PickAsset_ForCpu_PicksCpuBuildForCurrentPlatform()
    {
        var (asset, cudaRuntime) = CreateRelease().PickAsset(DeviceClass.Cpu);

        Assert.Null(cudaRuntime);
        if (IsMac)
            Assert.Equal($"llama-{Tag}-bin-macos-{Arch}.tar.gz", asset);
        else if (IsWindows)
            Assert.Equal($"llama-{Tag}-bin-win-cpu-{Arch}.zip", asset);
        else
            Assert.Equal($"llama-{Tag}-bin-ubuntu-{Arch}.tar.gz", asset);
    }

    [Theory]
    [InlineData(DeviceClass.DiscreteGpu)]
    [InlineData(DeviceClass.IntegratedGpu)]
    [InlineData(DeviceClass.Vulkan)]
    public void PickAsset_ForGpuDevices_PicksVulkanBuildOnWindowsAndLinux(DeviceClass device)
    {
        var (asset, cudaRuntime) = CreateRelease().PickAsset(device);

        Assert.Null(cudaRuntime);
        if (IsMac)
            Assert.Equal($"llama-{Tag}-bin-macos-{Arch}.tar.gz", asset);
        else if (IsWindows)
            Assert.EndsWith($"bin-win-vulkan-{Arch}.zip", asset);
        else
            Assert.EndsWith($"bin-ubuntu-vulkan-{Arch}.tar.gz", asset);
    }

    [Fact]
    public void PickAsset_ForCuda_OnWindowsX64_SelectsCudaBuildAndRuntime()
    {
        if (!(IsWindows && Arch == "x64"))
            return; // сценарий проверяется только на Windows x64

        var (asset, cudaRuntime) = CreateRelease().PickAsset(DeviceClass.Cuda);

        Assert.Contains("bin-win-cuda-12.4-x64", asset);
        Assert.Equal("cudart-llama-bin-win-cuda-12.4-x64.zip", cudaRuntime);
    }

    [Fact]
    public void PickAsset_ForCuda_OnLinuxX64_SelectsCudaBuildWithoutRuntime()
    {
        if (!(IsLinux && Arch == "x64"))
            return; // сценарий проверяется только на Linux x64

        var (asset, cudaRuntime) = CreateRelease().PickAsset(DeviceClass.Cuda);

        Assert.Contains("bin-ubuntu-cuda-12.8-x64", asset);
        Assert.Null(cudaRuntime);
    }

    [Fact]
    public void PickAsset_ForCuda_WithoutCudaAssets_Throws()
    {
        if (IsMac || Arch != "x64")
            return;

        var release = CreateRelease(
            $"llama-{Tag}-bin-win-vulkan-x64.zip",
            $"llama-{Tag}-bin-ubuntu-vulkan-x64.tar.gz");

        var exception = Assert.Throws<InvalidOperationException>(() => release.PickAsset(DeviceClass.Cuda));

        Assert.Contains("No llama.cpp asset", exception.Message);
    }

    [Fact]
    public void PickAsset_WhenNoAssetMatches_ReportsReleaseTagAndAvailableAssets()
    {
        var release = CreateRelease("llama-b9999-single-asset.zip");

        var exception = Assert.Throws<InvalidOperationException>(() => release.PickAsset(DeviceClass.Cpu));

        Assert.Contains("No llama.cpp asset", exception.Message);
        Assert.Contains(Tag, exception.Message);
        Assert.Contains("llama-b9999-single-asset.zip", exception.Message);
    }

    [Fact]
    public void PickAsset_IgnoresAssetsWithoutLlamaPrefix()
    {
        var release = CreateRelease("cudart-llama-bin-win-cuda-12.4-x64.zip");

        Assert.Throws<InvalidOperationException>(() => release.PickAsset(DeviceClass.Cpu));
    }
}
