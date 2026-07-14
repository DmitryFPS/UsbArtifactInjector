using System.Globalization;
using System.Text;
using UsbArtifactInjector.Models;

namespace UsbArtifactInjector.Services;

public sealed class SetupApiLogInjector
{
    private static readonly string InfDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.Windows),
        "INF");

    private static readonly string[] TargetLogFiles =
    [
        "setupapi.dev.log",
        "setupapi.app.log",
        "setupapi.off.log"
    ];

    public InjectionStepResult Inject(VirtualUsbDevice device)
    {
        var details = new List<string>();
        try
        {
            var sections = BuildSections(device);
            if (device.DryRun)
            {
                details.AddRange(sections.Select(s => s.Split('\n')[0]));
                return new InjectionStepResult
                {
                    StepName = "SetupAPI (setupapi.dev.log)",
                    Success = true,
                    Message = $"Симуляция: {sections.Count} секций × {TargetLogFiles.Length} файлов",
                    Details = details
                };
            }

            Directory.CreateDirectory(InfDirectory);
            foreach (var fileName in TargetLogFiles)
            {
                var logPath = Path.Combine(InfDirectory, fileName);
                if (!File.Exists(logPath))
                {
                    File.WriteAllText(logPath, string.Empty, Encoding.Unicode);
                    details.Add($"Создан {fileName}");
                }

                var payload = string.Join(Environment.NewLine, sections) + Environment.NewLine;
                File.AppendAllText(logPath, payload, Encoding.Unicode);
                details.Add(logPath);
            }

            details.AddRange(sections.Select(s => s.Split('\n')[0]));

            return new InjectionStepResult
            {
                StepName = "SetupAPI (setupapi.dev.log)",
                Success = true,
                Message = $"Добавлено секций: {sections.Count} в {TargetLogFiles.Length} журнал(а)",
                Details = details
            };
        }
        catch (Exception ex)
        {
            return new InjectionStepResult
            {
                StepName = "SetupAPI (setupapi.dev.log)",
                Success = false,
                Message = ex.Message,
                Details = details
            };
        }
    }

    private static List<string> BuildSections(VirtualUsbDevice device)
    {
        var sections = new List<string>();
        sections.Add(BuildSection(
            "Device Install (Hardware initiated)",
            device.UsbDeviceInstanceId,
            device.FirstConnectedUtc,
            ResolveUsbInstallClass(device)));

        if (device.Transport != DeviceTransportKind.MtpWpd)
        {
            sections.Add(BuildSection(
                "Device Install (Hardware initiated)",
                device.UsbStorInstanceId,
                device.FirstConnectedUtc.AddSeconds(2),
                @"USB\Class_08"));
        }

        if (device.Transport == DeviceTransportKind.UaspScsi)
        {
            sections.Add(BuildSection(
                "Device Install (Hardware initiated)",
                device.ScsiDeviceInstanceId,
                device.FirstConnectedUtc.AddSeconds(4),
                @"SCSI\Disk"));
        }

        if (device.Transport == DeviceTransportKind.MtpWpd)
        {
            sections.Add(BuildSection(
                "Device Install (Hardware initiated)",
                device.WpdDeviceInstanceId,
                device.FirstConnectedUtc.AddSeconds(2),
                @"USB\Class_06"));
        }

        sections.Add(BuildSection(
            "Device Install (Hardware initiated)",
            device.UsbDeviceInstanceId,
            device.LastConnectedUtc,
            ResolveUsbInstallClass(device)));

        return sections;
    }

    private static string ResolveUsbInstallClass(VirtualUsbDevice device) => device.Transport switch
    {
        DeviceTransportKind.MtpWpd => @"USB\Class_06",
        DeviceTransportKind.UaspScsi => @"USB\Class_08",
        _ => @"USB\Class_08"
    };

    private static string BuildSection(
        string title,
        string deviceInstanceId,
        DateTimeOffset timestamp,
        string installClass)
    {
        var local = timestamp.ToLocalTime();
        var timeText = local.ToString("yyyy/MM/dd HH:mm:ss.fff", CultureInfo.InvariantCulture);
        var endText = local.AddMilliseconds(375).ToString("yyyy/MM/dd HH:mm:ss.fff", CultureInfo.InvariantCulture);
        var driver = ResolveDriverLine(deviceInstanceId);

        return $"""
                >>>  [{title} - {deviceInstanceId}]
                >>>  Section start {timeText}
                     dvi: {title} - {deviceInstanceId}
                     dvi: Device Instance ID: {deviceInstanceId}
                     dvi: Install Device: {installClass}
                     dvi: Searching for hardware ID(s) with VID_{ExtractVid(deviceInstanceId)}&PID_{ExtractPid(deviceInstanceId)}
                     inf: Opened PNF: 'C:\Windows\INF\usbstor.inf'
                     dvi: Selected driver installs from section [USBSTOR.NT] in 'C:\Windows\INF\usbstor.inf'.
                     flq: Hardlinking 'C:\Windows\System32\drivers\USBSTOR.SYS' to 'C:\Windows\System32\DriverStore\FileRepository\usbstor.inf_amd64_{ExtractVid(deviceInstanceId)}{ExtractPid(deviceInstanceId)}\USBSTOR.SYS'.
                     {driver}
                     dvi: Install complete.
                <<<  Section end {endText}
                """;
    }

    private static string ResolveDriverLine(string deviceInstanceId)
    {
        if (deviceInstanceId.StartsWith(@"SCSI\", StringComparison.OrdinalIgnoreCase))
        {
            return "     flq: Hardlinking 'C:\\Windows\\System32\\drivers\\UASPStor.sys' to 'C:\\Windows\\System32\\DriverStore\\FileRepository\\uaspstor.inf_amd64_*\\UASPStor.sys'.";
        }

        if (deviceInstanceId.StartsWith(@"SWD\WPDBUSENUM\", StringComparison.OrdinalIgnoreCase))
        {
            return "     flq: Hardlinking 'C:\\Windows\\System32\\drivers\\WUDFRd.sys' to 'C:\\Windows\\System32\\DriverStore\\FileRepository\\wpdmtp.inf_amd64_*\\WUDFRd.sys'.";
        }

        return "     flq: Hardlinking 'C:\\Windows\\System32\\drivers\\USBSTOR.SYS' to 'C:\\Windows\\System32\\DriverStore\\FileRepository\\usbstor.inf_amd64_*\\USBSTOR.SYS'.";
    }

    private static string ExtractVid(string deviceInstanceId)
    {
        var index = deviceInstanceId.IndexOf("VID_", StringComparison.OrdinalIgnoreCase);
        return index >= 0 ? deviceInstanceId.Substring(index + 4, 4) : "0000";
    }

    private static string ExtractPid(string deviceInstanceId)
    {
        var index = deviceInstanceId.IndexOf("PID_", StringComparison.OrdinalIgnoreCase);
        return index >= 0 ? deviceInstanceId.Substring(index + 4, 4) : "0000";
    }
}
