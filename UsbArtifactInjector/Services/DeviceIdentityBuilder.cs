using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using UsbArtifactInjector.Models;

namespace UsbArtifactInjector.Services;

/// <summary>
/// Builds Windows PnP identity strings aligned with UsbForensicAudit parsers.
/// </summary>
public static class DeviceIdentityBuilder
{
    public const int DevCapUniqueId = 0x00000010;
    public const int DevCapSurpriseRemovalOk = 0x00000080;
    public const int DevCapRemovable = 0x00000004;

    public static string BuildParentIdPrefix(VirtualUsbDevice device)
    {
        var seed = $"{device.Vid}:{device.Pid}:{device.SerialNumber}";
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(seed));
        return Convert.ToHexString(hash.AsSpan(0, 4)).ToLowerInvariant();
    }

    public static string BuildScsiInstanceName(VirtualUsbDevice device)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{device.Vid}{device.Pid}{device.SerialNumber}"));
        var slot = BitConverter.ToUInt32(hash, 0) & 0x7FFF;
        return $"7&{slot:X}&0&000000";
    }

    public static string BuildWpdEnumSubKey(VirtualUsbDevice device) => device.EffectiveWpdEnumSubKey;

    public static string BuildWpdDeviceInstanceId(VirtualUsbDevice device) =>
        device.WpdDeviceInstanceId;

    public static string BuildPortableDevicesKey(VirtualUsbDevice device) =>
        $"USB#VID_{device.Vid}&PID_{device.Pid}#{device.SerialNumber}";

    public static string BuildDeviceMigrationKey(string deviceInstanceId) =>
        deviceInstanceId.Replace('\\', '#');

    public static string BuildMountedDevicesStorPath(VirtualUsbDevice device)
    {
        var family = device.UsbStorFamilyName;
        return $@"\??\USBSTOR#Disk&Ven_{Sanitize(device.VendorName)}&Prod_{Sanitize(device.ProductName)}&Rev_{device.Revision}#{device.SerialNumber}&0#{{{device.ContainerId:D}}}";
    }

    public static string[] BuildUsbCompatibleIds(DeviceTransportKind transport) => transport switch
    {
        DeviceTransportKind.MtpWpd =>
        [
            @"USB\Class_06&SubClass_01&Prot_01",
            @"USB\Class_06&SubClass_01",
            @"USB\Class_06"
        ],
        DeviceTransportKind.UaspScsi =>
        [
            @"USB\Class_08&SubClass_06&Prot_62",
            @"USB\Class_08&SubClass_06&Prot_50",
            @"USB\Class_08&SubClass_06",
            @"USB\Class_08"
        ],
        _ =>
        [
            @"USB\Class_08&SubClass_06&Prot_50",
            @"USB\Class_08&SubClass_06",
            @"USB\Class_08"
        ]
    };

    public static string[] BuildUsbLocationPaths(VirtualUsbDevice device)
    {
        if (ShouldOmitMassStorageLocationPaths(device))
        {
            return [];
        }

        var serial = device.SerialNumber;
        return
        [
            $@"PCIROOT(0)#USBROOT(0)#USB(4#{device.VidPidKey}#{serial})",
            $@"USBROOT(0)#USB(4#{device.VidPidKey}#{serial})"
        ];
    }

    /// <summary>
    /// USBDeview shows Hub/Port for mass storage when LocationPaths are present; real flash drives leave it empty.
    /// </summary>
    public static bool ShouldOmitMassStorageLocationPaths(VirtualUsbDevice device) =>
        device.Transport == DeviceTransportKind.MassStorage;

    public static int BuildUsbCapabilities(VirtualUsbDevice device)
    {
        var caps = DevCapSurpriseRemovalOk;
        if (!device.IgnoreHardwareSerial && LooksLikeHardwareSerial(device.SerialNumber))
        {
            caps |= DevCapUniqueId;
        }

        if (device.Transport is DeviceTransportKind.MassStorage or DeviceTransportKind.UaspScsi)
        {
            caps |= DevCapRemovable;
        }

        return caps;
    }

    public static bool LooksLikeHardwareSerial(string? serial) =>
        !string.IsNullOrWhiteSpace(serial)
        && !serial.Contains('&', StringComparison.Ordinal);

    public static bool IsUsbDeviewMassStorageService(string? service) =>
        string.Equals(service, "USBSTOR", StringComparison.OrdinalIgnoreCase)
        || string.Equals(service, "UASPStor", StringComparison.OrdinalIgnoreCase);

    public static string[] BuildScsiLocationPaths(VirtualUsbDevice device)
    {
        var serial = device.SerialNumber;
        return
        [
            $@"PCIROOT(0)#USBROOT(0)#USB(4#{device.VidPidKey}#{serial})",
            $@"USBROOT(0)#USB(4#{device.VidPidKey}#{serial})"
        ];
    }

    public static string BuildUsbFlagsCompactKey(VirtualUsbDevice device)
    {
        var rev = device.Revision.Replace(".", "", StringComparison.Ordinal);
        if (rev.Length < 4)
        {
            rev = rev.PadRight(4, '0');
        }

        return $"{device.Vid.ToUpperInvariant()}{device.Pid.ToUpperInvariant()}{rev[..4].ToUpperInvariant()}";
    }

    public static string BuildUsbFlagsIgnoreKey(VirtualUsbDevice device) =>
        $"IgnoreHWSerNum{device.Vid.ToUpperInvariant()}{device.Pid.ToUpperInvariant()}";

    /// <summary>
    /// Windows USB enum expects USB\VID_xxxx&amp;PID_yyyy&amp;REV_zzzz first, not bare VID_&amp;PID_.
    /// </summary>
    public static string[] BuildUsbHardwareIds(VirtualUsbDevice device) =>
    [
        $@"USB\{device.VidPidKey}&REV_{FormatUsbRevisionBcd(device.Revision)}",
        $@"USB\{device.VidPidKey}"
    ];

    public static string FormatUsbRevisionBcd(string revision)
    {
        var parts = revision.Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var major = parts.Length > 0 && int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var m)
            ? m
            : 1;
        var minor = parts.Length > 1 && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)
            ? n
            : 0;
        return $"{major:X2}{minor:X2}";
    }

    public static string BuildUsbDriverValue(VirtualUsbDevice device)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{device.Vid}{device.Pid}{device.SerialNumber}"));
        var slot = (BitConverter.ToUInt32(hash, 0) % 49) + 1;
        return $@"{WindowsPnPGuids.UsbSetupClass}\{slot:D4}";
    }

    public static bool IsInvalidUsbHardwareIdList(string[]? hardwareIds) =>
        hardwareIds is { Length: > 0 }
        && hardwareIds[0].StartsWith("VID_", StringComparison.OrdinalIgnoreCase)
        && !hardwareIds[0].StartsWith(@"USB\", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Windows/USBDeview expect INF-style DeviceDesc: @file.inf,%resource%;Display Name
    /// </summary>
    public static string BuildInfStyleDeviceDesc(string infFile, string resourceId, string displayName)
    {
        var name = displayName.Trim();
        return $"@{infFile},{resourceId};{name}";
    }

    public static string BuildUsbEnumDeviceDesc(VirtualUsbDevice device) =>
        device.Transport switch
        {
            DeviceTransportKind.MassStorage or DeviceTransportKind.UaspScsi =>
                BuildInfStyleDeviceDesc(
                    "usbstor.inf",
                    "%genericbulkonly.devicedesc%",
                    "USB Mass Storage Device"),
            DeviceTransportKind.MtpWpd =>
                BuildWpdDeviceDesc(device),
            _ =>
                BuildInfStyleDeviceDesc(
                    "usbstor.inf",
                    "%generic.devicedesc%",
                    $"{device.VendorName} {device.ProductName}".Trim())
        };

    public static string BuildUsbEnumMfg(VirtualUsbDevice device) =>
        device.Transport switch
        {
            DeviceTransportKind.MassStorage or DeviceTransportKind.UaspScsi =>
                BuildInfStyleDeviceDesc(
                    "usbstor.inf",
                    "%generic.mfg%",
                    "Compatible USB storage device"),
            _ => device.VendorName
        };

    public static string BuildUsbStorDeviceDesc(VirtualUsbDevice device) =>
        BuildInfStyleDeviceDesc(
            "usbstor.inf",
            "%generic.devicedesc%",
            $"{device.VendorName} {device.ProductName}".Trim());

    public static string BuildScsiDeviceDesc(VirtualUsbDevice device) =>
        BuildInfStyleDeviceDesc(
            "disk.inf",
            "%generic.mfg%",
            $"{device.VendorName} {device.ProductName}".Trim());

    public static string BuildWpdDeviceDesc(VirtualUsbDevice device) =>
        BuildInfStyleDeviceDesc(
            "wpdmtp.inf",
            "%wpdmtp.devicedesc%",
            device.ProductName);

    public static int BuildUsbHubPortNumber(VirtualUsbDevice device)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{device.Vid}{device.Pid}{device.SerialNumber}"));
        return (int)(BitConverter.ToUInt32(hash, 0) % 14) + 1;
    }

    /// <summary>
    /// Real Windows/USBDeview mass-storage rows use Port_#NNNN.Hub_#0001 in Device Name (USB enum layer).
    /// </summary>
    public static string BuildLocationInformation(VirtualUsbDevice device) =>
        device.Transport switch
        {
            DeviceTransportKind.MassStorage or DeviceTransportKind.UaspScsi =>
                $"Port_#{BuildUsbHubPortNumber(device):D4}.Hub_#0001",
            _ => string.Empty
        };

    public static bool IsWindowsPortHubLocationInformation(string? value) =>
        !string.IsNullOrWhiteSpace(value)
        && WindowsPortHubLocationPattern.IsMatch(value);

    public static bool NeedsUsbLocationInformationRepair(string? value) =>
        !IsWindowsPortHubLocationInformation(value);

    public static bool IsMisleadingHubLocationInformation(string? value) =>
        IsWindowsPortHubLocationInformation(value);

    public static string[] BuildUsbStorCompatibleIds() =>
    [
        @"USBSTOR\Disk",
        @"USBSTOR\RAW",
        @"GenDisk"
    ];

    public static string Sanitize(string value)
    {
        var chars = value.Where(char.IsLetterOrDigit).Take(20).ToArray();
        return chars.Length == 0 ? "Device" : new string(chars);
    }

    private static readonly Regex WindowsPortHubLocationPattern =
        new(@"^Port_#\d{4}\.Hub_#0001$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
}
