using UsbArtifactInjector.Services;
using Xunit;

namespace UsbArtifactInjector.Tests;

public sealed class RegistryHelperTests
{
    [Fact]
    public void BuildDeviceMigrationKey_replaces_backslashes_with_hash()
    {
        var key = DeviceIdentityBuilder.BuildDeviceMigrationKey(@"USB\VID_1234&PID_5678\SERIAL");
        Assert.Equal("USB#VID_1234&PID_5678#SERIAL", key);
    }

    [Fact]
    public void ResolveControlSetPrefixes_single_mode_returns_one_prefix()
    {
        var prefixes = RegistryHelper.ResolveControlSetPrefixes(allControlSets: false).ToList();
        Assert.Single(prefixes);
        Assert.StartsWith(@"SYSTEM\", prefixes[0], StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void BuildMbrMapping_is_12_bytes()
    {
        var bytes = RegistryHelper.BuildMbrMapping(0xDEADBEEF, 0);
        Assert.Equal(12, bytes.Length);
        Assert.Equal(0xEFu, bytes[0]);
        Assert.Equal(0xBEu, bytes[1]);
        Assert.Equal(0xADu, bytes[2]);
        Assert.Equal(0xDEu, bytes[3]);
    }

    [Fact]
    public void BuildUtf16DevicePath_is_null_terminated_utf16()
    {
        var bytes = RegistryHelper.BuildUtf16DevicePath(@"\??\USBSTOR#Disk");
        Assert.Equal(0, bytes[^2]);
        Assert.Equal(0, bytes[^1]);
        Assert.True(bytes.Length > 2);
    }
}
