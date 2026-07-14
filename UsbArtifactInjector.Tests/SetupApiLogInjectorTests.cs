using UsbArtifactInjector.Models;
using UsbArtifactInjector.Services;
using Xunit;

namespace UsbArtifactInjector.Tests;

public sealed class SetupApiLogInjectorTests
{
    [Theory]
    [InlineData(DeviceTransportKind.MassStorage)]
    [InlineData(DeviceTransportKind.UaspScsi)]
    [InlineData(DeviceTransportKind.MtpWpd)]
    public void DryRun_sections_contain_required_parser_markers(DeviceTransportKind transport)
    {
        var device = TestDevices.Create(transport: transport, dryRun: true);
        var result = new SetupApiLogInjector().Inject(device);

        Assert.True(result.Success);
        var header = string.Join('\n', result.Details);
        Assert.Contains(">>>  [Device Install", header, StringComparison.Ordinal);
        Assert.Contains("VID_1234", header, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("PID_5678", header, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void MassStorage_includes_usb_and_usbstor_sections()
    {
        var device = TestDevices.Create(transport: DeviceTransportKind.MassStorage, dryRun: true);
        var result = new SetupApiLogInjector().Inject(device);
        var joined = string.Join('\n', result.Details);

        Assert.Contains(device.UsbDeviceInstanceId, joined, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(device.UsbStorInstanceId, joined, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Uasp_includes_scsi_section()
    {
        var device = TestDevices.Create(transport: DeviceTransportKind.UaspScsi, dryRun: true);
        var result = new SetupApiLogInjector().Inject(device);
        var joined = string.Join('\n', result.Details);

        Assert.Contains(device.ScsiDeviceInstanceId, joined, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Mtp_includes_wpd_section()
    {
        var device = TestDevices.Create(transport: DeviceTransportKind.MtpWpd, dryRun: true);
        var result = new SetupApiLogInjector().Inject(device);
        var joined = string.Join('\n', result.Details);

        Assert.Contains(device.WpdDeviceInstanceId, joined, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(device.UsbStorInstanceId, joined, StringComparison.OrdinalIgnoreCase);
    }
}
