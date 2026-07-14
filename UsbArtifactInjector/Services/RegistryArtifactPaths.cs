using UsbArtifactInjector.Models;

namespace UsbArtifactInjector.Services;

/// <summary>
/// Registry paths created by <see cref="RegistryInjector"/> — used for cleanup and tests.
/// </summary>
internal static class RegistryArtifactPaths
{
    internal static IEnumerable<string> EnumerateSubKeyPaths(VirtualUsbDevice device, string prefix)
    {
        yield return $@"{prefix}\Enum\USB\{device.VidPidKey}\{device.SerialNumber}";
        yield return $@"{prefix}\Control\usbflags\{DeviceIdentityBuilder.BuildUsbFlagsCompactKey(device)}";

        if (device.IgnoreHardwareSerial)
        {
            yield return $@"{prefix}\Control\usbflags\{DeviceIdentityBuilder.BuildUsbFlagsIgnoreKey(device)}";
        }

        var containerId = device.ContainerId.ToString("B").ToUpperInvariant();
        yield return $@"{prefix}\Control\DeviceContainers\{containerId}";

        if (device.Transport != DeviceTransportKind.MtpWpd)
        {
            yield return $@"{prefix}\Enum\USBSTOR\{device.UsbStorFamilyName}\{device.SerialNumber}&0";
            yield return $@"{prefix}\Control\usbstor\{device.Vid.ToUpperInvariant()}{device.Pid.ToUpperInvariant()}";
        }

        if (device.Transport == DeviceTransportKind.UaspScsi)
        {
            yield return $@"{prefix}\Enum\SCSI\{device.ScsiFamilyName}\{device.EffectiveScsiInstanceName}";
        }

        if (device.Transport == DeviceTransportKind.MtpWpd)
        {
            yield return $@"{prefix}\Enum\SWD\WPDBUSENUM\{device.EffectiveWpdEnumSubKey}";
            yield return $@"SOFTWARE\Microsoft\Windows Portable Devices\Devices\{DeviceIdentityBuilder.BuildPortableDevicesKey(device)}";
        }

        foreach (var migrationKey in RegistryArtifactPaths.EnumerateLegacyDeviceMigrationKeys(device))
        {
            yield return $@"{prefix}\Control\DeviceMigration\Devices\{migrationKey}";
        }
    }

    internal static IEnumerable<string> EnumerateLegacyDeviceMigrationKeys(VirtualUsbDevice device)
    {
        yield return DeviceIdentityBuilder.BuildDeviceMigrationKey(device.UsbDeviceInstanceId);

        if (device.Transport != DeviceTransportKind.MtpWpd)
        {
            yield return DeviceIdentityBuilder.BuildDeviceMigrationKey(device.UsbStorInstanceId);
        }

        if (device.Transport == DeviceTransportKind.UaspScsi)
        {
            yield return DeviceIdentityBuilder.BuildDeviceMigrationKey(device.ScsiDeviceInstanceId);
        }
    }

    internal static IEnumerable<string> EnumerateMountedDevicesValueNames(VirtualUsbDevice device, bool forCleanup = false)
    {
        if (string.IsNullOrWhiteSpace(device.DriveLetter))
        {
            yield break;
        }

        var letter = char.ToUpperInvariant(device.DriveLetter.Trim().TrimEnd(':')[0]);
        yield return $@"\DosDevices\{letter}:";

        if (!device.IncludeExtendedMountedDevices && !forCleanup)
        {
            yield break;
        }

        yield return $@"\??\Volume{{{device.VolumeGuid:D}}}";

        if (!string.IsNullOrWhiteSpace(device.VolumeSerialNumber))
        {
            var vsn = device.VolumeSerialNumber.Trim().TrimStart('0', 'x', 'X').PadLeft(8, '0')[..8].ToUpperInvariant();
            yield return $@"\??\Volume{vsn}";
        }
    }
}
