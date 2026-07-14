using System.Globalization;
using System.Xml.Linq;
using UsbArtifactInjector.Models;

namespace UsbArtifactInjector.Services;

public sealed class EventLogInjector
{
    private const string KernelPnpProvider = "Microsoft-Windows-Kernel-PnP";
    private const string SecurityProvider = "Microsoft-Windows-Security-Auditing";
    private const string PartitionProvider = "Microsoft-Windows-Partition";
    private const string StorageClassProvider = "Microsoft-Windows-Storage-ClassPnP";

    private const string WpdMtpProvider = "Microsoft-Windows-WPD-MTPClassDriver";
    private const string DeviceSetupProvider = "Microsoft-Windows-DeviceSetupManager";

    private static readonly string[] OptionalChannels =
    [
        "Microsoft-Windows-Kernel-PnP/Configuration",
        "Microsoft-Windows-Partition/Diagnostic",
        "Microsoft-Windows-Storage-ClassPnP/Operational",
        "Microsoft-Windows-WPD-MTPClassDriver/Operational",
        "Microsoft-Windows-DeviceSetupManager/Operational"
    ];

    public InjectionStepResult Inject(VirtualUsbDevice device)
    {
        var details = new List<string>();
        var warnings = new List<string>();

        try
        {
            var events = BuildEventPlan(device);
            if (device.DryRun)
            {
                details.AddRange(events.Select(e =>
                    $"{e.Channel} / {e.Provider} / {e.EventId} / {e.DeviceInstanceId} @ {e.Timestamp:u}"));
                return new InjectionStepResult
                {
                    StepName = "Event Log (Kernel-PnP/Security/Partition)",
                    Success = true,
                    Message = $"Симуляция: {events.Count} событий",
                    Details = details
                };
            }

            foreach (var channel in OptionalChannels)
            {
                EventLogChannelHelper.EnsureChannelEnabled(channel, details, warnings);
            }

            var errors = new List<string>();
            var written = 0;
            var recordSeeds = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            EventLogChannelHelper.WithEventLogServiceStopped(() =>
            {
                foreach (var planned in events)
                {
                    try
                    {
                        if (!recordSeeds.TryGetValue(planned.Channel, out var seed))
                        {
                            seed = ReadNextRecordIdSeed(planned.Channel);
                            recordSeeds[planned.Channel] = seed;
                        }

                        InjectSingleEvent(planned, ref seed, details);
                        recordSeeds[planned.Channel] = seed;
                        written++;
                    }
                    catch (Exception ex)
                    {
                        errors.Add($"{planned.Channel}/{planned.EventId}: {ex.Message}");
                    }
                }

                return true;
            }, details, warnings);

            details.AddRange(warnings.Select(w => "⚠ " + w));

            var allWritten = errors.Count == 0;
            var lockOnlyFailures = errors.Count > 0
                && errors.All(e => e.Contains("being used by another process", StringComparison.OrdinalIgnoreCase));
            var partialOperational = written > 0 && lockOnlyFailures;

            return new InjectionStepResult
            {
                StepName = "Event Log (Kernel-PnP/Security/Partition)",
                Success = allWritten || partialOperational,
                Message = allWritten
                    ? $"Записано событий: {written}"
                    : partialOperational
                        ? $"Записано {written}/{events.Count} (operational-каналы; System/Security заблокированы службой Event Log)"
                        : $"Записано {written}/{events.Count}. {string.Join("; ", errors.Take(3))}",
                Details = details
            };
        }
        catch (Exception ex)
        {
            return new InjectionStepResult
            {
                StepName = "Event Log (Kernel-PnP/Security/Partition)",
                Success = false,
                Message = ex.Message,
                Details = details
            };
        }
    }

    private static IReadOnlyList<PlannedEvent> BuildEventPlan(VirtualUsbDevice device)
    {
        var list = new List<PlannedEvent>
        {
            CreateKernelPnp("System", device.UsbDeviceInstanceId, 410, device.FirstConnectedUtc, required: true),
            CreateKernelPnp("System", device.UsbDeviceInstanceId, 410, device.LastConnectedUtc, required: true),
            CreateSecurity(device.UsbDeviceInstanceId, device.ProductName, WindowsPnPGuids.UsbSetupClass, "USB", device.LastConnectedUtc, required: true)
        };

        if (device.LastDisconnectedUtc.HasValue)
        {
            list.Add(CreateKernelPnp("System", device.UsbDeviceInstanceId, 420, device.LastDisconnectedUtc.Value, required: false));
        }

        list.Add(CreateKernelPnp(
            "Microsoft-Windows-Kernel-PnP/Configuration",
            device.UsbDeviceInstanceId,
            410,
            device.LastConnectedUtc,
            required: false));

        if (device.Transport != DeviceTransportKind.MtpWpd)
        {
            list.Add(CreateKernelPnp("System", device.UsbStorInstanceId, 410, device.FirstConnectedUtc.AddSeconds(1), required: true));
            list.Add(CreateKernelPnp("System", device.UsbStorInstanceId, 410, device.LastConnectedUtc.AddSeconds(1), required: false));
            list.Add(CreateSecurity(
                device.UsbStorInstanceId,
                $"{device.VendorName} {device.ProductName}",
                WindowsPnPGuids.DiskDriveSetupClass,
                "DiskDrive",
                device.LastConnectedUtc.AddSeconds(1),
                required: true));

            list.Add(CreateKernelPnp(
                "Microsoft-Windows-Kernel-PnP/Configuration",
                device.UsbStorInstanceId,
                410,
                device.LastConnectedUtc.AddSeconds(1),
                required: false));

            list.Add(CreateStorageClass(device.UsbStorInstanceId, device.LastConnectedUtc.AddSeconds(2)));
            list.Add(CreatePartition(
                device,
                device.LastConnectedUtc.AddSeconds(3),
                device.VolumeSerialNumber ?? GenerateVsn()));
        }

        if (device.Transport == DeviceTransportKind.UaspScsi)
        {
            list.Add(CreateKernelPnp("System", device.ScsiDeviceInstanceId, 410, device.FirstConnectedUtc.AddSeconds(4), required: false));
        }

        if (device.Transport == DeviceTransportKind.MtpWpd)
        {
            list.Add(CreateWpdMtp(device.WpdDeviceInstanceId, device.LastConnectedUtc.AddSeconds(1)));
            list.Add(CreateSecurity(
                device.WpdDeviceInstanceId,
                device.ProductName,
                WindowsPnPGuids.UsbSetupClass,
                "WPD",
                device.LastConnectedUtc.AddSeconds(1),
                required: false));
        }

        list.Add(CreateDeviceSetup(device.UsbDeviceInstanceId, device.LastConnectedUtc.AddSeconds(1)));

        return list;
    }

    private static PlannedEvent CreateKernelPnp(string channel, string instanceId, int eventId, DateTimeOffset timestamp, bool required) =>
        new(
            Channel: channel,
            Provider: KernelPnpProvider,
            EventId: eventId,
            DeviceInstanceId: instanceId,
            Timestamp: timestamp,
            RequiresServiceStop: false,
            Required: required,
            ExtraFields: null);

    private static PlannedEvent CreateSecurity(
        string deviceId,
        string deviceName,
        string classId,
        string className,
        DateTimeOffset timestamp,
        bool required) =>
        new(
            Channel: "Security",
            Provider: SecurityProvider,
            EventId: 6416,
            DeviceInstanceId: deviceId,
            Timestamp: timestamp,
            RequiresServiceStop: true,
            Required: required,
            ExtraFields: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["DeviceName"] = deviceName,
                ["ClassId"] = classId,
                ["ClassName"] = className,
                ["VendorIds"] = ExtractVidPid(deviceId),
                ["DeviceDescription"] = deviceName
            });

    private static PlannedEvent CreatePartition(VirtualUsbDevice device, DateTimeOffset timestamp, string volumeSerial) =>
        new(
            Channel: "Microsoft-Windows-Partition/Diagnostic",
            Provider: PartitionProvider,
            EventId: 1006,
            DeviceInstanceId: $@"STORAGE\Volume{{{device.VolumeGuid}}}",
            Timestamp: timestamp,
            RequiresServiceStop: false,
            Required: false,
            ExtraFields: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["VolumeSerialNumber"] = volumeSerial,
                ["DiskNumber"] = "1",
                ["PartitionNumber"] = "1"
            });

    private static PlannedEvent CreateStorageClass(string deviceId, DateTimeOffset timestamp) =>
        new(
            Channel: "Microsoft-Windows-Storage-ClassPnP/Operational",
            Provider: StorageClassProvider,
            EventId: 507,
            DeviceInstanceId: deviceId,
            Timestamp: timestamp,
            RequiresServiceStop: false,
            Required: false,
            ExtraFields: null);

    private static PlannedEvent CreateWpdMtp(string deviceId, DateTimeOffset timestamp) =>
        new(
            Channel: "Microsoft-Windows-WPD-MTPClassDriver/Operational",
            Provider: WpdMtpProvider,
            EventId: 1000,
            DeviceInstanceId: deviceId,
            Timestamp: timestamp,
            RequiresServiceStop: false,
            Required: false,
            ExtraFields: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["DeviceInstanceId"] = deviceId
            });

    private static PlannedEvent CreateDeviceSetup(string deviceId, DateTimeOffset timestamp) =>
        new(
            Channel: "Microsoft-Windows-DeviceSetupManager/Operational",
            Provider: DeviceSetupProvider,
            EventId: 112,
            DeviceInstanceId: deviceId,
            Timestamp: timestamp,
            RequiresServiceStop: false,
            Required: false,
            ExtraFields: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["DeviceInstanceId"] = deviceId
            });

    private static void InjectSingleEvent(PlannedEvent planned, ref long nextRecordId, List<string> details)
    {
        var channelPath = EventLogChannelHelper.ResolveEvtxPath(planned.Channel);
        if (!File.Exists(channelPath))
        {
            throw new FileNotFoundException("Канал журнала не найден", channelPath);
        }

        var recordId = nextRecordId++;
        var xml = BuildEventXml(planned, recordId);
        var appender = new EvtxAppender(channelPath);
        appender.AppendXmlEvent(xml, planned.Timestamp, recordId);
        details.Add($"{planned.Channel} Event {planned.EventId} (record {recordId}) → {channelPath}");
    }

    private static long ReadNextRecordIdSeed(string channel)
    {
        try
        {
            var channelPath = EventLogChannelHelper.ResolveEvtxPath(channel);
            if (!File.Exists(channelPath))
            {
                return Random.Shared.NextInt64(50_000, 500_000);
            }

            using var stream = File.OpenRead(channelPath);
            Span<byte> buffer = stackalloc byte[8];
            stream.Seek(96, SeekOrigin.Begin);
            _ = stream.Read(buffer);
            var next = BitConverter.ToInt64(buffer);
            return next > 0 ? next : Random.Shared.NextInt64(50_000, 500_000);
        }
        catch
        {
            return Random.Shared.NextInt64(50_000, 500_000);
        }
    }

    internal static string BuildEventXml(PlannedEvent planned, long recordId)
    {
        var computer = Environment.MachineName;
        var time = planned.Timestamp.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffffffK", CultureInfo.InvariantCulture);
        var fieldName = planned.Provider == SecurityProvider ? "DeviceId" : "DeviceInstanceId";

        var eventData = new List<XElement>
        {
            new("Data", new XAttribute("Name", fieldName), planned.DeviceInstanceId)
        };

        if (planned.ExtraFields is not null)
        {
            foreach (var pair in planned.ExtraFields)
            {
                eventData.Add(new XElement("Data", new XAttribute("Name", pair.Key), pair.Value));
            }
        }

        var doc = new XDocument(
            new XElement(XName.Get("Event", "http://schemas.microsoft.com/win/2004/08/events/event"),
                new XElement("System",
                    new XElement("Provider", new XAttribute("Name", planned.Provider)),
                    new XElement("EventID", planned.EventId),
                    new XElement("Version", 0),
                    new XElement("Level", planned.EventId == 420 ? 4 : 4),
                    new XElement("Task", 0),
                    new XElement("Opcode", 0),
                    new XElement("Keywords", "0x8000000000000000"),
                    new XElement("TimeCreated", new XAttribute("SystemTime", time)),
                    new XElement("EventRecordID", recordId),
                    new XElement("Channel", planned.Channel),
                    new XElement("Computer", computer),
                    new XElement("Security")
                ),
                new XElement("EventData", eventData)));

        return doc.ToString(SaveOptions.DisableFormatting);
    }

    private static string ExtractVidPid(string deviceId)
    {
        var vidIndex = deviceId.IndexOf("VID_", StringComparison.OrdinalIgnoreCase);
        var pidIndex = deviceId.IndexOf("PID_", StringComparison.OrdinalIgnoreCase);
        if (vidIndex < 0 || pidIndex < 0)
        {
            return "";
        }

        var vid = deviceId.Substring(vidIndex + 4, 4);
        var pid = deviceId.Substring(pidIndex + 4, 4);
        return $"{vid}&{pid}";
    }

    private static string GenerateVsn()
    {
        var value = Random.Shared.Next(0x10000000, 0x7FFFFFFF);
        return value.ToString("X8", CultureInfo.InvariantCulture);
    }

    internal sealed record PlannedEvent(
        string Channel,
        string Provider,
        int EventId,
        string DeviceInstanceId,
        DateTimeOffset Timestamp,
        bool RequiresServiceStop,
        bool Required,
        IReadOnlyDictionary<string, string>? ExtraFields);
}
