using System.Text;
using UsbArtifactInjector.Services;
using Xunit;

namespace UsbArtifactInjector.Tests;

public sealed class StaleArtifactCleanerTests
{
    [Fact]
    public void IsInjectorMountedDevicesValue_detects_zero_offset_volume_stub()
    {
        var bytes = new byte[12];
        BitConverter.TryWriteBytes(bytes.AsSpan(0, 4), 0xDEADBEEFu);
        Assert.True(StaleArtifactCleaner.IsInjectorMountedDevicesValue(@"\??\Volume{11111111-2222-3333-4444-555555555555}", bytes));
    }

    [Fact]
    public void IsInjectorMountedDevicesValue_detects_usbstor_device_path()
    {
        var path = @"\??\USBSTOR#Disk&Ven_SanDisk&Prod_IntegrationTestDevic&Rev_1.00#TST_12345678&0#{AAAAAAAA-BBBB-CCCC-DDDD-EEEEEEEEEEEE}";
        var bytes = Encoding.Unicode.GetBytes(path + "\0");
        Assert.True(StaleArtifactCleaner.IsInjectorMountedDevicesValue(@"\DosDevices\T:", bytes));
    }

    [Fact]
    public void IsInjectorMountedDevicesValue_ignores_gpt_dosdevices_mapping()
    {
        var bytes = Encoding.ASCII.GetBytes("DMIO:ID:" + Guid.NewGuid().ToString("N"));
        Assert.False(StaleArtifactCleaner.IsInjectorMountedDevicesValue(@"\DosDevices\C:", bytes));
    }
}
