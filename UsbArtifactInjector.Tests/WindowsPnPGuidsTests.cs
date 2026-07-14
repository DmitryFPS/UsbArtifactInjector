using UsbArtifactInjector.Models;
using UsbArtifactInjector.Services;
using Xunit;

namespace UsbArtifactInjector.Tests;

public sealed class WindowsPnPGuidsTests
{
    [Fact]
    public void UsbSetupClass_and_UsbDeviceInterface_are_different()
    {
        Assert.NotEqual(WindowsPnPGuids.UsbSetupClass, WindowsPnPGuids.UsbDeviceInterface);
    }

    [Fact]
    public void Guids_match_microsoft_documentation()
    {
        Assert.Equal("{36FC9E60-C465-11CF-8056-444553540000}", WindowsPnPGuids.UsbSetupClass, ignoreCase: true);
        Assert.Equal("{A5DCBF10-6530-11D2-901F-00C04FB951ED}", WindowsPnPGuids.UsbDeviceInterface, ignoreCase: true);
        Assert.Equal("{53F56307-B6BF-11D0-94F2-00A0C91EFB8B}", WindowsPnPGuids.DiskDriveSetupClass, ignoreCase: true);
        Assert.Equal("{53F56308-B6BF-11D0-94F2-00A0C91EFB8B}", WindowsPnPGuids.CdRomSetupClass, ignoreCase: true);
    }
}
