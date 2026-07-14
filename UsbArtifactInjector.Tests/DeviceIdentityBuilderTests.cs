using UsbArtifactInjector.Models;
using UsbArtifactInjector.Services;
using Xunit;

namespace UsbArtifactInjector.Tests;

public sealed class DeviceIdentityBuilderTests
{
    [Fact]
    public void BuildUsbEnumDeviceDesc_uses_generic_mass_storage_on_usb_layer()
    {
        var device = TestDevices.Create(vendorName: "Kingston Technology", productName: "DataTraveler Micro");
        var desc = DeviceIdentityBuilder.BuildUsbEnumDeviceDesc(device);
        Assert.Equal("@usbstor.inf,%genericbulkonly.devicedesc%;USB Mass Storage Device", desc);
    }

    [Fact]
    public void BuildUsbStorDeviceDesc_keeps_vendor_product_name()
    {
        var device = TestDevices.Create(vendorName: "Kingston Technology", productName: "DataTraveler Micro");
        var desc = DeviceIdentityBuilder.BuildUsbStorDeviceDesc(device);
        Assert.EndsWith("Kingston Technology DataTraveler Micro", desc, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildLocationInformation_uses_port_hub_format_for_mass_storage()
    {
        var device = TestDevices.Create(
            serialNumber: "ABC123",
            productName: "DataTraveler Ultimate G3");
        var location = DeviceIdentityBuilder.BuildLocationInformation(device);
        Assert.Matches(@"^Port_#\d{4}\.Hub_#0001$", location);
    }

    [Fact]
    public void BuildLocationInformation_is_empty_for_mtp()
    {
        var device = TestDevices.Create(transport: DeviceTransportKind.MtpWpd, productName: "Phone");
        Assert.Equal(string.Empty, DeviceIdentityBuilder.BuildLocationInformation(device));
    }

    [Fact]
    public void BuildUsbLocationPaths_is_empty_for_mass_storage()
    {
        var device = TestDevices.Create(serialNumber: "F610F19A0B6B");
        var paths = DeviceIdentityBuilder.BuildUsbLocationPaths(device);
        Assert.Empty(paths);
    }

    [Fact]
    public void BuildUsbCapabilities_includes_unique_id_for_hardware_serial()
    {
        var device = TestDevices.Create(serialNumber: "F610F19A0B6B");
        var caps = DeviceIdentityBuilder.BuildUsbCapabilities(device);
        Assert.Equal(
            DeviceIdentityBuilder.DevCapUniqueId
            | DeviceIdentityBuilder.DevCapSurpriseRemovalOk
            | DeviceIdentityBuilder.DevCapRemovable,
            caps);
    }

    [Fact]
    public void BuildUsbCapabilities_omits_unique_id_for_generated_instance_id()
    {
        var device = TestDevices.Create(serialNumber: "6&c00634e&0&3");
        var caps = DeviceIdentityBuilder.BuildUsbCapabilities(device);
        Assert.Equal(DeviceIdentityBuilder.DevCapSurpriseRemovalOk | DeviceIdentityBuilder.DevCapRemovable, caps);
    }

    [Theory]
    [InlineData("Port_#0004.Hub_#0001", true)]
    [InlineData("Port_#0014.Hub_#0001", true)]
    [InlineData("DataTraveler Micro", false)]
    [InlineData("Bus Number 0, Target Id 0, LUN 0", false)]
    [InlineData("", false)]
    public void IsWindowsPortHubLocationInformation_detects_real_windows_format(string value, bool expected)
    {
        Assert.Equal(expected, DeviceIdentityBuilder.IsWindowsPortHubLocationInformation(value));
    }

    [Fact]
    public void BuildUsbHardwareIds_use_windows_usb_prefix_and_revision()
    {
        var device = TestDevices.Create(revision: "1.00");
        var ids = DeviceIdentityBuilder.BuildUsbHardwareIds(device);

        Assert.Equal(@"USB\VID_1234&PID_5678&REV_0100", ids[0], ignoreCase: true);
        Assert.Equal(@"USB\VID_1234&PID_5678", ids[1], ignoreCase: true);
        Assert.False(DeviceIdentityBuilder.IsInvalidUsbHardwareIdList(ids));
    }

    [Fact]
    public void IsInvalidUsbHardwareIdList_detects_legacy_injector_format()
    {
        Assert.True(DeviceIdentityBuilder.IsInvalidUsbHardwareIdList(["VID_1234&PID_5678", @"USB\VID_1234&PID_5678"]));
        Assert.False(DeviceIdentityBuilder.IsInvalidUsbHardwareIdList([@"USB\VID_1234&PID_5678&REV_0100"]));
    }

    [Fact]
    public void BuildUsbDriverValue_uses_usb_setup_class()
    {
        var device = TestDevices.Create();
        var driver = DeviceIdentityBuilder.BuildUsbDriverValue(device);
        Assert.StartsWith($@"{WindowsPnPGuids.UsbSetupClass}\", driver, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void BuildUsbFlagsCompactKey_uses_vid_pid_revision()
    {
        var device = TestDevices.Create(revision: "1.00");
        var key = DeviceIdentityBuilder.BuildUsbFlagsCompactKey(device);
        Assert.Equal("123456781000", key);
    }

    [Fact]
    public void BuildPortableDevicesKey_matches_forensic_audit_format()
    {
        var device = TestDevices.Create();
        var key = DeviceIdentityBuilder.BuildPortableDevicesKey(device);
        Assert.Equal("USB#VID_1234&PID_5678#SERIAL123", key);
    }

    [Fact]
    public void BuildMountedDevicesStorPath_includes_container_guid()
    {
        var device = CreateDevice();
        var path = DeviceIdentityBuilder.BuildMountedDevicesStorPath(device);
        Assert.Contains("USBSTOR#Disk&Ven_TestVendor&Prod_TestProduct", path, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(device.ContainerId.ToString("D"), path, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(DeviceTransportKind.MassStorage, "USB\\Class_08")]
    [InlineData(DeviceTransportKind.MtpWpd, "USB\\Class_06")]
    [InlineData(DeviceTransportKind.UaspScsi, "USB\\Class_08")]
    public void BuildUsbCompatibleIds_are_transport_specific(DeviceTransportKind transport, string expectedPrefix)
    {
        var ids = DeviceIdentityBuilder.BuildUsbCompatibleIds(transport);
        Assert.Contains(ids, id => id.StartsWith(expectedPrefix, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void VirtualUsbDevice_generates_stable_scsi_instance_name()
    {
        var device = CreateDevice(transport: DeviceTransportKind.UaspScsi);
        Assert.Matches(@"^7&[0-9A-F]+&0&000000$", device.EffectiveScsiInstanceName);
        Assert.StartsWith(@"SCSI\Disk&Ven_TestVendor&Prod_TestProduct", device.ScsiDeviceInstanceId, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void VirtualUsbDevice_wpd_instance_matches_audit_fixture_shape()
    {
        var containerId = Guid.Parse("A1B2C3D4-E5F6-7890-ABCD-EF1234567890");
        var device = CreateDevice(transport: DeviceTransportKind.MtpWpd, containerId: containerId);
        Assert.EndsWith("#0000000000000000", device.EffectiveWpdEnumSubKey, StringComparison.Ordinal);
        Assert.StartsWith(@"SWD\WPDBUSENUM\{", device.WpdDeviceInstanceId, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(InjectionDepth.RegistryOnly, false, false, false)]
    [InlineData(InjectionDepth.RegistryAndSetupApi, true, false, false)]
    [InlineData(InjectionDepth.Full, true, true, true)]
    public void InjectionDepth_controls_layers(
        InjectionDepth depth,
        bool setupApi,
        bool eventLog,
        bool userProfile)
    {
        var device = CreateDevice(depth: depth);
        Assert.Equal(setupApi, device.ShouldInjectSetupApi);
        Assert.Equal(eventLog, device.ShouldInjectEventLog);
        Assert.Equal(userProfile, device.ShouldInjectUserProfile);
    }

    private static VirtualUsbDevice CreateDevice(
        DeviceTransportKind transport = DeviceTransportKind.MassStorage,
        InjectionDepth depth = InjectionDepth.Full,
        string revision = "1.00",
        Guid? containerId = null) =>
        TestDevices.Create(transport: transport, depth: depth, containerId: containerId, dryRun: true);
}
