using FullLineCompletionSetup;
using Xunit;

namespace FullLineCompletion.Tests.Setup;

public class DeviceDetectionTests
{
    [Theory]
    [InlineData("NVIDIA GeForce RTX 4070", DeviceClass.DiscreteGpu)]
    [InlineData("NVIDIA GeForce GTX 1660 Ti", DeviceClass.DiscreteGpu)]
    [InlineData("NVIDIA Quadro P2200", DeviceClass.DiscreteGpu)]
    [InlineData("NVIDIA RTX A4000", DeviceClass.DiscreteGpu)]
    [InlineData("NVIDIA Tesla T4", DeviceClass.DiscreteGpu)]
    [InlineData("NVIDIA NVS 510", DeviceClass.DiscreteGpu)]
    [InlineData("nvidia geforce rtx 3060", DeviceClass.DiscreteGpu)]
    [InlineData("AMD Radeon RX 7800 XT", DeviceClass.DiscreteGpu)]
    [InlineData("AMD Radeon Pro W6800", DeviceClass.DiscreteGpu)]
    [InlineData("AMD Instinct MI210", DeviceClass.DiscreteGpu)]
    [InlineData("AMD FirePro W7100", DeviceClass.DiscreteGpu)]
    [InlineData("Intel(R) UHD Graphics 630", DeviceClass.IntegratedGpu)]
    [InlineData("Intel(R) Iris(R) Xe Graphics", DeviceClass.IntegratedGpu)]
    [InlineData("AMD Radeon(TM) Graphics", DeviceClass.IntegratedGpu)]
    [InlineData("Microsoft Basic Display Adapter", DeviceClass.IntegratedGpu)]
    public void Classify_DetectsDeviceClassByName(string name, DeviceClass expected)
    {
        var device = DeviceDetection.Classify(name);

        Assert.Equal(expected, device.Class);
        Assert.Equal(name, device.Name);
    }

    [Fact]
    public void Classify_SetsDetailText()
    {
        Assert.Equal("discrete GPU", DeviceDetection.Classify("NVIDIA GeForce RTX 4090").Detail);
        Assert.Equal("integrated GPU", DeviceDetection.Classify("Intel(R) HD Graphics 530").Detail);
    }

    [Fact]
    public void HostOs_ReturnsMetalOnlyOnMacOs()
    {
        Assert.Equal(
            OperatingSystem.IsMacOS() ? DeviceClass.Metal : DeviceClass.Auto,
            DeviceDetection.HostOs());
    }

    [Fact]
    public void DetectedDevice_ToString_FormatsClassNameAndDetail()
    {
        var device = new DetectedDevice(DeviceClass.DiscreteGpu, "NVIDIA GeForce RTX 4070", "discrete GPU");

        Assert.Equal("DiscreteGpu: NVIDIA GeForce RTX 4070 (discrete GPU)", device.ToString());
    }
}
