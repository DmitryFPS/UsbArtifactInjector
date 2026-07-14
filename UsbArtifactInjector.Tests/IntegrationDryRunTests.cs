using UsbArtifactInjector.Models;
using UsbArtifactInjector.Services;
using Xunit;

namespace UsbArtifactInjector.Tests;

internal static class TestDevices
{
    public static VirtualUsbDevice Create(
        DeviceTransportKind transport = DeviceTransportKind.MassStorage,
        InjectionDepth depth = InjectionDepth.Full,
        bool dryRun = false,
        bool writeAllControlSets = false,
        bool validateAfterInject = false,
        string? driveLetter = null,
        Guid? containerId = null,
        string revision = "1.00",
        string? vendorName = null,
        string? productName = null,
        string? serialNumber = null,
        bool includeDeviceMigration = false,
        bool includeExtendedMountedDevices = false) =>
        new()
        {
            Vid = "1234",
            Pid = "5678",
            VendorName = vendorName ?? "Test Vendor",
            ProductName = productName ?? "Test Product",
            SerialNumber = serialNumber ?? "SERIAL123",
            Transport = transport,
            Revision = revision,
            ContainerId = containerId ?? Guid.Parse("AAAAAAAA-BBBB-CCCC-DDDD-EEEEEEEEEEEE"),
            DriveLetter = driveLetter,
            VolumeSerialNumber = "A1B2C3D4",
            FirstConnectedUtc = new DateTimeOffset(2025, 1, 10, 10, 0, 0, TimeSpan.FromHours(3)),
            LastConnectedUtc = new DateTimeOffset(2025, 6, 15, 14, 30, 0, TimeSpan.FromHours(3)),
            LastDisconnectedUtc = new DateTimeOffset(2025, 6, 15, 15, 0, 0, TimeSpan.FromHours(3)),
            Depth = depth,
            WriteAllControlSets = writeAllControlSets,
            IncludeDeviceMigration = includeDeviceMigration,
            IncludeExtendedMountedDevices = includeExtendedMountedDevices,
            IncludeSetupApiLog = true,
            IncludeEventLog = true,
            IncludeUserProfileArtifacts = true,
            ValidateAfterInject = validateAfterInject,
            DryRun = dryRun
        };
}

public sealed class UserProfileInjectorDryRunTests
{
    [Fact]
    public void DryRun_skips_when_drive_letter_missing()
    {
        var device = TestDevices.Create(dryRun: true, driveLetter: null);
        var result = new UserProfileInjector().Inject(device);

        Assert.True(result.Success);
        Assert.Equal("Записано элементов: 1", result.Message);
    }

    [Fact]
    public void DryRun_with_drive_letter_lists_profile_artifacts()
    {
        var device = TestDevices.Create(dryRun: true, driveLetter: "G");
        var result = new UserProfileInjector().Inject(device);
        var joined = string.Join('\n', result.Details);

        Assert.True(result.Success);
        Assert.Contains("MountPoints2", joined, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("TypedPaths", joined, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("AutoplayHandlers", joined, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(".lnk", joined, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Mtp_dryRun_includes_portable_devices_profile()
    {
        var device = TestDevices.Create(transport: DeviceTransportKind.MtpWpd, dryRun: true, driveLetter: null);
        var joined = string.Join('\n', new UserProfileInjector().Inject(device).Details);

        Assert.Contains("Portable Devices", joined, StringComparison.OrdinalIgnoreCase);
    }
}

public sealed class EventLogChannelHelperTests
{
    [Theory]
    [InlineData("System", "System.evtx")]
    [InlineData("Microsoft-Windows-Kernel-PnP/Configuration", "Microsoft-Windows-Kernel-PnP%4Configuration.evtx")]
    public void ResolveEvtxPath_maps_channel_to_file_name(string channel, string expectedFile)
    {
        var path = EventLogChannelHelper.ResolveEvtxPath(channel);
        Assert.EndsWith(expectedFile, path, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("winevt", path, StringComparison.OrdinalIgnoreCase);
    }
}

public sealed class LnkBuilderTests
{
    [Fact]
    public void CreateShortcut_produces_valid_lnk_header()
    {
        var bytes = LnkBuilder.CreateShortcut(@"E:\README.txt", "A1B2C3D4");
        Assert.Equal(0x4C, bytes[0]);
        Assert.True(bytes.Length > 76);
    }
}
