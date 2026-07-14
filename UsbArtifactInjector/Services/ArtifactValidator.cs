using Microsoft.Win32;
using UsbArtifactInjector.Models;

namespace UsbArtifactInjector.Services;

/// <summary>
/// Post-injection round-trip validation against paths read by UsbForensicAudit.
/// </summary>
public sealed class ArtifactValidator
{
    public ArtifactValidationResult Validate(VirtualUsbDevice device)
    {
        var checks = new List<string>();
        var issues = new List<string>();
        var prefix = RegistryHelper.CurrentControlSetPrefix();

        AssertKeyExists(
            $@"{prefix}\Enum\USB\{device.VidPidKey}\{device.SerialNumber}",
            "USB Enum",
            checks,
            issues);

        AssertValue(
            $@"{prefix}\Enum\USB\{device.VidPidKey}\{device.SerialNumber}",
            "ContainerID",
            device.ContainerId.ToString("B").ToUpperInvariant(),
            checks,
            issues);

        AssertInfDeviceDesc(
            $@"{prefix}\Enum\USB\{device.VidPidKey}\{device.SerialNumber}",
            "USB DeviceDesc",
            DeviceIdentityBuilder.BuildUsbEnumDeviceDesc(device),
            checks,
            issues);

        AssertUsbHardwareIds(
            $@"{prefix}\Enum\USB\{device.VidPidKey}\{device.SerialNumber}",
            checks,
            issues);

        if (device.Transport == DeviceTransportKind.MassStorage && !device.IgnoreHardwareSerial)
        {
            AssertDwordValue(
                $@"{prefix}\Enum\USB\{device.VidPidKey}\{device.SerialNumber}",
                "Capabilities",
                DeviceIdentityBuilder.BuildUsbCapabilities(device),
                checks,
                issues);

            AssertValue(
                $@"{prefix}\Enum\USB\{device.VidPidKey}\{device.SerialNumber}",
                "LocationInformation",
                DeviceIdentityBuilder.BuildLocationInformation(device),
                checks,
                issues);
        }

        if (device.Transport != DeviceTransportKind.MtpWpd)
        {
            AssertKeyExists(
                $@"{prefix}\Enum\USBSTOR\{device.UsbStorFamilyName}\{device.SerialNumber}&0",
                "USBSTOR Enum",
                checks,
                issues);

            AssertInfDeviceDesc(
                $@"{prefix}\Enum\USBSTOR\{device.UsbStorFamilyName}\{device.SerialNumber}&0",
                "USBSTOR DeviceDesc",
                checks,
                issues);

            AssertValueExists(
                $@"{prefix}\Enum\USBSTOR\{device.UsbStorFamilyName}\{device.SerialNumber}&0",
                "ParentIdPrefix",
                checks,
                issues);
        }

        if (device.Transport == DeviceTransportKind.UaspScsi)
        {
            var scsiFamily = $"Disk&Ven_{DeviceIdentityBuilder.Sanitize(device.VendorName)}&Prod_{DeviceIdentityBuilder.Sanitize(device.ProductName)}&Rev_{device.Revision}";
            AssertKeyExists(
                $@"{prefix}\Enum\SCSI\{scsiFamily}\{device.ScsiInstanceName}",
                "SCSI Enum",
                checks,
                issues);
        }

        if (device.Transport == DeviceTransportKind.MtpWpd)
        {
            var wpdSubKey = device.EffectiveWpdEnumSubKey;
            AssertKeyExists($@"{prefix}\Enum\SWD\WPDBUSENUM\{wpdSubKey}", "WPD Enum", checks, issues);
            AssertKeyExists(
                $@"SOFTWARE\Microsoft\Windows Portable Devices\Devices\{DeviceIdentityBuilder.BuildPortableDevicesKey(device)}",
                "Portable Devices catalog",
                checks,
                issues,
                Registry.LocalMachine);
        }

        var usbFlagsKey = DeviceIdentityBuilder.BuildUsbFlagsCompactKey(device);
        AssertKeyExists($@"{prefix}\Control\usbflags\{usbFlagsKey}", "usbflags", checks, issues);

        var containerId = device.ContainerId.ToString("B").ToUpperInvariant();
        AssertKeyExists($@"{prefix}\Control\DeviceContainers\{containerId}", "DeviceContainers", checks, issues);

        AssertPnpDates($@"{prefix}\Enum\USB\{device.VidPidKey}\{device.SerialNumber}", device, checks, issues);

        if (!string.IsNullOrWhiteSpace(device.DriveLetter))
        {
            var letter = char.ToUpperInvariant(device.DriveLetter.Trim().TrimEnd(':')[0]);
            AssertRegistryValuePresent(@"SYSTEM\MountedDevices", $@"\DosDevices\{letter}:", checks, issues);
        }

        var score = checks.Count == 0
            ? 0
            : (int)Math.Round(100.0 * (checks.Count - issues.Count) / checks.Count);

        return new ArtifactValidationResult
        {
            Success = issues.Count == 0,
            Score = score,
            Checks = checks,
            Issues = issues
        };
    }

    private static void AssertKeyExists(
        string path,
        string label,
        List<string> checks,
        List<string> issues,
        RegistryKey? root = null)
    {
        checks.Add(label);
        root ??= Registry.LocalMachine;
        try
        {
            using var key = root.OpenSubKey(path);
            if (key is null)
            {
                issues.Add($"{label}: ключ не найден ({path})");
            }
        }
        catch (Exception ex)
        {
            issues.Add($"{label}: {ex.Message}");
        }
    }

    private static void AssertValue(
        string path,
        string valueName,
        string expected,
        List<string> checks,
        List<string> issues,
        RegistryKey? root = null)
    {
        checks.Add($"{path}\\{valueName}");
        root ??= Registry.LocalMachine;
        try
        {
            using var key = root.OpenSubKey(path);
            var actual = key?.GetValue(valueName)?.ToString();
            if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
            {
                issues.Add($"{valueName}: ожидалось {expected}, получено {actual ?? "<null>"}");
            }
        }
        catch (Exception ex)
        {
            issues.Add($"{valueName}: {ex.Message}");
        }
    }

    private static void AssertUsbHardwareIds(
        string path,
        List<string> checks,
        List<string> issues,
        RegistryKey? root = null)
    {
        checks.Add("USB HardwareID");
        root ??= Registry.LocalMachine;
        try
        {
            using var key = root.OpenSubKey(path);
            var hardwareIds = key?.GetValue("HardwareID") as string[];
            if (DeviceIdentityBuilder.IsInvalidUsbHardwareIdList(hardwareIds))
            {
                issues.Add($"USB HardwareID: ожидался формат USB\\VID_...&PID_...&REV_..., получено {hardwareIds?[0] ?? "<null>"}");
            }
        }
        catch (Exception ex)
        {
            issues.Add($"USB HardwareID: {ex.Message}");
        }
    }

    private static void AssertDwordValue(
        string path,
        string valueName,
        int expected,
        List<string> checks,
        List<string> issues,
        RegistryKey? root = null)
    {
        checks.Add($"{path}\\{valueName}");
        root ??= Registry.LocalMachine;
        try
        {
            using var key = root.OpenSubKey(path);
            var actual = key?.GetValue(valueName);
            if (actual is not int intValue || intValue != expected)
            {
                issues.Add($"{valueName}: ожидалось 0x{expected:X}, получено {actual ?? "<null>"}");
            }
        }
        catch (Exception ex)
        {
            issues.Add($"{valueName}: {ex.Message}");
        }
    }

    private static void AssertInfDeviceDesc(
        string path,
        string label,
        List<string> checks,
        List<string> issues,
        RegistryKey? root = null) =>
        AssertInfDeviceDesc(path, label, null, checks, issues, root);

    private static void AssertInfDeviceDesc(
        string path,
        string label,
        string? expectedSuffix,
        List<string> checks,
        List<string> issues,
        RegistryKey? root = null)
    {
        checks.Add(label);
        root ??= Registry.LocalMachine;
        try
        {
            using var key = root.OpenSubKey(path);
            var actual = key?.GetValue("DeviceDesc")?.ToString();
            if (string.IsNullOrWhiteSpace(actual)
                || !actual.StartsWith('@')
                || actual.IndexOf(';') <= 1)
            {
                issues.Add($"{label}: ожидался INF-формат @file.inf,%id%;Name, получено {actual ?? "<null>"}");
                return;
            }

            if (!string.IsNullOrWhiteSpace(expectedSuffix)
                && !actual.EndsWith(expectedSuffix, StringComparison.OrdinalIgnoreCase))
            {
                issues.Add($"{label}: ожидался суффикс {expectedSuffix}, получено {actual}");
            }
        }
        catch (Exception ex)
        {
            issues.Add($"{label}: {ex.Message}");
        }
    }

    private static void AssertRegistryValuePresent(
        string path,
        string valueName,
        List<string> checks,
        List<string> issues,
        RegistryKey? root = null)
    {
        checks.Add($"{path}\\{valueName}");
        root ??= Registry.LocalMachine;
        try
        {
            using var key = root.OpenSubKey(path);
            if (key?.GetValue(valueName) is null)
            {
                issues.Add($"{valueName}: значение отсутствует ({path})");
            }
        }
        catch (Exception ex)
        {
            issues.Add($"{valueName}: {ex.Message}");
        }
    }

    private static void AssertValueExists(
        string path,
        string valueName,
        List<string> checks,
        List<string> issues,
        RegistryKey? root = null)
    {
        checks.Add($"{path}\\{valueName}");
        root ??= Registry.LocalMachine;
        try
        {
            using var key = root.OpenSubKey(path);
            var actual = key?.GetValue(valueName)?.ToString();
            if (string.IsNullOrWhiteSpace(actual))
            {
                issues.Add($"{valueName}: значение отсутствует ({path})");
            }
        }
        catch (Exception ex)
        {
            issues.Add($"{valueName}: {ex.Message}");
        }
    }

    private static void AssertValueExists(
        string path,
        string valueName,
        List<string> checks,
        List<string> issues)
    {
        AssertValueExists(path, valueName, checks, issues, Registry.LocalMachine);
    }

    private static void AssertPnpDates(
        string instancePath,
        VirtualUsbDevice device,
        List<string> checks,
        List<string> issues)
    {
        const string propertySet = @"Properties\{83da6326-97a6-4088-9453-a1923f573b29}";
        checks.Add("PnP 0065 FirstInstallDate");
        checks.Add("PnP 0066 LastArrivalDate");

        try
        {
            using var key = Registry.LocalMachine.OpenSubKey($@"{instancePath}\{propertySet}\0065");
            if (key?.GetValue("") is not byte[] firstBytes || firstBytes.Length < 8)
            {
                issues.Add("PnP 0065: FILETIME отсутствует");
            }
            else
            {
                var first = DateTime.FromFileTimeUtc(BitConverter.ToInt64(firstBytes, firstBytes.Length - 8));
                if (Math.Abs((first - device.FirstConnectedUtc.UtcDateTime).TotalMinutes) > 2)
                {
                    issues.Add($"PnP 0065: расхождение даты ({first:u})");
                }
            }

            using var lastKey = Registry.LocalMachine.OpenSubKey($@"{instancePath}\{propertySet}\0066");
            if (lastKey?.GetValue("") is not byte[] lastBytes || lastBytes.Length < 8)
            {
                issues.Add("PnP 0066: FILETIME отсутствует");
            }
        }
        catch (Exception ex)
        {
            issues.Add($"PnP dates: {ex.Message}");
        }
    }
}
