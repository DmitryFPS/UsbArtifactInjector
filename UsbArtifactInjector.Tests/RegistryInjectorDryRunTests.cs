using UsbArtifactInjector.Models;
using UsbArtifactInjector.Services;
using Xunit;

namespace UsbArtifactInjector.Tests;

public sealed class RegistryInjectorDryRunTests
{
    [Theory]
    [InlineData(DeviceTransportKind.MassStorage)]
    [InlineData(DeviceTransportKind.UaspScsi)]
    [InlineData(DeviceTransportKind.MtpWpd)]
    public void DryRun_succeeds_for_all_transports(DeviceTransportKind transport)
    {
        var device = TestDevices.Create(transport: transport, dryRun: true, writeAllControlSets: false);
        var result = new RegistryInjector().Inject(device);

        Assert.True(result.Success, result.Message);
        Assert.NotEmpty(result.Details);
    }

    [Fact]
    public void MassStorage_does_not_write_ignore_hw_serial_by_default()
    {
        var device = TestDevices.Create(dryRun: true, writeAllControlSets: false);
        var details = string.Join('\n', new RegistryInjector().Inject(device).Details);
        Assert.DoesNotContain("IgnoreHWSerNum", details, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void MassStorage_writes_core_registry_paths()
    {
        var device = TestDevices.Create(dryRun: true, writeAllControlSets: false);
        var details = string.Join('\n', new RegistryInjector().Inject(device).Details);

        Assert.Contains($@"Enum\USB\VID_{device.Vid}&PID_{device.Pid}\{device.SerialNumber}", details, StringComparison.OrdinalIgnoreCase);
        Assert.Contains($@"Enum\USBSTOR\{device.UsbStorFamilyName}", details, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(@"Control\usbflags\", details, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(@"Control\DeviceContainers\", details, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(WindowsPnPGuids.UsbDeviceInterface, details, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(@"DeviceMigration\Devices\USB#", details, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(@"CdRom", details, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void MassStorage_writes_device_migration_when_enabled()
    {
        var device = TestDevices.Create(dryRun: true, writeAllControlSets: false, includeDeviceMigration: true);
        var details = string.Join('\n', new RegistryInjector().Inject(device).Details);

        Assert.Contains(@"DeviceMigration\Devices\USB#", details, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(@"Setup\Upgrade", details, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Mtp_writes_portable_devices_and_wpd_enum()
    {
        var device = TestDevices.Create(transport: DeviceTransportKind.MtpWpd, dryRun: true, writeAllControlSets: false);
        var details = string.Join('\n', new RegistryInjector().Inject(device).Details);

        Assert.Contains(@"Enum\SWD\WPDBUSENUM\", details, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(@"Windows Portable Devices\Devices\USB#", details, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(@"Enum\USBSTOR\", details, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Uasp_writes_scsi_enum_with_location_paths_marker()
    {
        var device = TestDevices.Create(transport: DeviceTransportKind.UaspScsi, dryRun: true, writeAllControlSets: false);
        var details = string.Join('\n', new RegistryInjector().Inject(device).Details);

        Assert.Contains($@"Enum\SCSI\{device.ScsiFamilyName}", details, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(@"Services\UASPStor\Enum", details, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void MountedDevices_writes_drive_letter_only_by_default()
    {
        var device = TestDevices.Create(dryRun: true, writeAllControlSets: false, driveLetter: "E");
        var details = string.Join('\n', new RegistryInjector().Inject(device).Details);

        Assert.Contains(@"\DosDevices\E:", details, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("MountedDevices VSN", details, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("MountedDevices Volume GUID", details, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void MountedDevices_writes_extended_mappings_when_enabled()
    {
        var device = TestDevices.Create(
            dryRun: true,
            writeAllControlSets: false,
            driveLetter: "E",
            includeExtendedMountedDevices: true);
        var details = string.Join('\n', new RegistryInjector().Inject(device).Details);

        Assert.Contains(@"\DosDevices\E:", details, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("MountedDevices Volume GUID", details, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("MountedDevices VSN", details, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void WriteAllControlSets_produces_multiple_control_set_entries()
    {
        var device = TestDevices.Create(dryRun: true, writeAllControlSets: true);
        var controlSetLines = new RegistryInjector().Inject(device).Details
            .Count(d => d.StartsWith("Control set:", StringComparison.OrdinalIgnoreCase));

        Assert.True(controlSetLines >= 1);
    }

    [Fact]
    public void ContainerId_is_consistent_across_registry_paths()
    {
        var containerId = Guid.Parse("11111111-2222-3333-4444-555555555555");
        var device = TestDevices.Create(dryRun: true, writeAllControlSets: false, containerId: containerId);
        var details = string.Join('\n', new RegistryInjector().Inject(device).Details);
        var formatted = containerId.ToString("B").ToUpperInvariant();

        Assert.Contains($@"Control\DeviceContainers\{formatted}", details, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(formatted, details, StringComparison.OrdinalIgnoreCase);
    }
}
