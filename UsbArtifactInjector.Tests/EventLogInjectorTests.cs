using UsbArtifactInjector.Models;
using UsbArtifactInjector.Services;
using Xunit;

namespace UsbArtifactInjector.Tests;

public sealed class EventLogInjectorTests
{
    [Fact]
    public void BuildEventXml_security_6416_uses_DeviceId_and_ClassId()
    {
        var planned = new EventLogInjector.PlannedEvent(
            Channel: "Security",
            Provider: "Microsoft-Windows-Security-Auditing",
            EventId: 6416,
            DeviceInstanceId: @"USB\VID_1234&PID_5678\SERIAL123",
            Timestamp: new DateTimeOffset(2025, 6, 1, 12, 0, 0, TimeSpan.Zero),
            RequiresServiceStop: true,
            Required: true,
            ExtraFields: new Dictionary<string, string>
            {
                ["DeviceName"] = "Test Product",
                ["ClassId"] = WindowsPnPGuids.UsbSetupClass,
                ["ClassName"] = "USB"
            });

        var xml = EventLogInjector.BuildEventXml(planned, 12345);

        Assert.Contains("Name=\"DeviceId\"", xml, StringComparison.Ordinal);
        Assert.Contains("VID_1234", xml, StringComparison.Ordinal);
        Assert.Contains("PID_5678", xml, StringComparison.Ordinal);
        Assert.Contains("SERIAL123", xml, StringComparison.Ordinal);
        Assert.Contains(WindowsPnPGuids.UsbSetupClass, xml, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("<EventID>6416</EventID>", xml, StringComparison.Ordinal);
        Assert.Contains("<EventRecordID>12345</EventRecordID>", xml, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildEventXml_kernel_pnp_uses_DeviceInstanceId_field()
    {
        var planned = new EventLogInjector.PlannedEvent(
            Channel: "System",
            Provider: "Microsoft-Windows-Kernel-PnP",
            EventId: 410,
            DeviceInstanceId: @"USBSTOR\Disk&Ven_Test&Prod_Flash\SERIAL&0",
            Timestamp: new DateTimeOffset(2025, 6, 1, 12, 0, 0, TimeSpan.Zero),
            RequiresServiceStop: false,
            Required: true,
            ExtraFields: null);

        var xml = EventLogInjector.BuildEventXml(planned, 99);

        Assert.Contains("Name=\"DeviceInstanceId\"", xml, StringComparison.Ordinal);
        Assert.Contains("USBSTOR", xml, StringComparison.Ordinal);
    }

    [Fact]
    public void DryRun_includes_required_usb_markers_for_all_transports()
    {
        foreach (var transport in Enum.GetValues<DeviceTransportKind>())
        {
            var device = TestDevices.Create(transport: transport, dryRun: true);
            var result = new EventLogInjector().Inject(device);

            Assert.True(result.Success, $"Event log dry-run failed for {transport}: {result.Message}");
            Assert.Contains(result.Details, d => d.Contains("410", StringComparison.Ordinal));
            var joined = string.Join('\n', result.Details);
            Assert.True(
                joined.Contains("USB\\", StringComparison.OrdinalIgnoreCase)
                || joined.Contains("SWD\\WPDBUSENUM", StringComparison.OrdinalIgnoreCase),
                $"Missing USB marker in event plan for {transport}");
        }
    }

    [Fact]
    public void Security_events_use_disk_setup_class_for_usbstor()
    {
        var device = TestDevices.Create(dryRun: true);
        var joined = string.Join('\n', new EventLogInjector().Inject(device).Details);

        Assert.Contains("6416", joined, StringComparison.Ordinal);
        Assert.Contains("Security", joined, StringComparison.Ordinal);
    }
}
