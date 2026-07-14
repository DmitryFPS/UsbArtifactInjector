using Microsoft.Win32;
using UsbArtifactInjector.Models;

namespace UsbArtifactInjector.Services;

public sealed class RegistryInjector
{
    public InjectionStepResult Inject(VirtualUsbDevice device)
    {
        var details = new List<string>();

        try
        {
            var lm = Registry.LocalMachine;
            foreach (var prefix in RegistryHelper.ResolveControlSetPrefixes(device.WriteAllControlSets))
            {
                WriteUsbEnum(lm, prefix, device, details);
                WriteUsbStorEnum(lm, prefix, device, details);

                if (device.Transport == DeviceTransportKind.UaspScsi)
                {
                    WriteScsiEnum(lm, prefix, device, details);
                }

                if (device.Transport == DeviceTransportKind.MtpWpd)
                {
                    WriteWpdEnum(lm, prefix, device, details);
                }

                WriteUsbFlags(lm, prefix, device, details);
                WriteControlUsbStor(lm, prefix, device, details);
                WriteDeviceContainer(lm, prefix, device, details);
                WriteUsbCoreDeviceClass(lm, prefix, device, details);
                WriteStorageDeviceClassLinks(lm, prefix, device, details);
                WriteServicesEnum(lm, prefix, device, details);
                WritePnpDates(lm, prefix, device, details);

                if (device.IncludeDeviceMigration)
                {
                    WriteDeviceMigration(lm, prefix, device, details);
                }

                details.Add($"Control set: {prefix}");
            }

            if (device.Transport == DeviceTransportKind.MtpWpd)
            {
                WritePortableDevicesCatalog(lm, device, details);
            }

            if (!string.IsNullOrWhiteSpace(device.DriveLetter))
            {
                WriteMountedDevices(lm, device, details);
            }
            else
            {
                details.Add("MountedDevices: пропущено (буква диска не задана)");
            }

            return new InjectionStepResult
            {
                StepName = "Реестр (PnP/USBSTOR/usbflags)",
                Success = true,
                Message = $"Записано ключей/значений: {details.Count}",
                Details = details
            };
        }
        catch (Exception ex)
        {
            return new InjectionStepResult
            {
                StepName = "Реестр (PnP/USBSTOR/usbflags)",
                Success = false,
                Message = ex.Message,
                Details = details
            };
        }
    }

    private static void WriteUsbEnum(RegistryKey lm, string prefix, VirtualUsbDevice device, List<string> details)
    {
        var instancePath = $@"{prefix}\Enum\USB\{device.VidPidKey}\{device.SerialNumber}";
        var service = device.Transport switch
        {
            DeviceTransportKind.UaspScsi => "UASPStor",
            DeviceTransportKind.MtpWpd => "WUDFWpdMtp",
            _ => "USBSTOR"
        };

        RegistryHelper.SetString(lm, instancePath, "ClassGUID", WindowsPnPGuids.UsbSetupClass, device.DryRun);
        RegistryHelper.SetString(lm, instancePath, "ContainerID", device.ContainerId.ToString("B").ToUpperInvariant(), device.DryRun);
        var usbDesc = DeviceIdentityBuilder.BuildUsbEnumDeviceDesc(device);
        RegistryHelper.SetString(lm, instancePath, "DeviceDesc", usbDesc, device.DryRun);
        if (device.Transport is DeviceTransportKind.MassStorage or DeviceTransportKind.UaspScsi)
        {
            RegistryHelper.DeleteOptionalValue(lm, instancePath, "FriendlyName", device.DryRun);
            RegistryHelper.DeleteOptionalValue(lm, instancePath, "ParentIdPrefix", device.DryRun);
            RegistryHelper.SetString(lm, instancePath, "Mfg", DeviceIdentityBuilder.BuildUsbEnumMfg(device), device.DryRun);
            RegistryHelper.SetDword(lm, instancePath, "Address", DeviceIdentityBuilder.BuildUsbHubPortNumber(device), device.DryRun);
        }
        else
        {
            RegistryHelper.SetString(lm, instancePath, "FriendlyName", device.ProductName, device.DryRun);
            RegistryHelper.SetString(lm, instancePath, "Mfg", device.VendorName, device.DryRun);
            RegistryHelper.SetString(lm, instancePath, "ParentIdPrefix", device.EffectiveParentIdPrefix, device.DryRun);
        }

        RegistryHelper.SetString(lm, instancePath, "Service", service, device.DryRun);
        RegistryHelper.SetString(lm, instancePath, "Driver", DeviceIdentityBuilder.BuildUsbDriverValue(device), device.DryRun);
        RegistryHelper.SetDword(lm, instancePath, "ConfigFlags", 0, device.DryRun);
        RegistryHelper.SetDword(lm, instancePath, "Capabilities", DeviceIdentityBuilder.BuildUsbCapabilities(device), device.DryRun);
        RegistryHelper.SetOptionalString(lm, instancePath, "LocationInformation",
            DeviceIdentityBuilder.BuildLocationInformation(device), device.DryRun);
        RegistryHelper.SetMultiString(lm, instancePath, "HardwareID",
            DeviceIdentityBuilder.BuildUsbHardwareIds(device), device.DryRun);
        RegistryHelper.SetMultiString(lm, instancePath, "CompatibleIDs",
            DeviceIdentityBuilder.BuildUsbCompatibleIds(device.Transport), device.DryRun);
        RegistryHelper.SetOptionalMultiString(lm, instancePath, "LocationPaths",
            DeviceIdentityBuilder.BuildUsbLocationPaths(device), device.DryRun);

        details.Add(instancePath);
    }

    private static void WriteUsbStorEnum(RegistryKey lm, string prefix, VirtualUsbDevice device, List<string> details)
    {
        if (device.Transport == DeviceTransportKind.MtpWpd)
        {
            return;
        }

        var instance = $"{device.SerialNumber}&0";
        var instancePath = $@"{prefix}\Enum\USBSTOR\{device.UsbStorFamilyName}\{instance}";
        var service = device.Transport == DeviceTransportKind.UaspScsi ? "UASPStor" : "USBSTOR";

        RegistryHelper.SetString(lm, instancePath, "ClassGUID", WindowsPnPGuids.DiskDriveSetupClass, device.DryRun);
        RegistryHelper.SetString(lm, instancePath, "ContainerID", device.ContainerId.ToString("B").ToUpperInvariant(), device.DryRun);
        RegistryHelper.SetString(lm, instancePath, "DeviceDesc", DeviceIdentityBuilder.BuildUsbStorDeviceDesc(device), device.DryRun);
        RegistryHelper.SetString(lm, instancePath, "FriendlyName", device.ProductName, device.DryRun);
        RegistryHelper.SetString(lm, instancePath, "Mfg", device.VendorName, device.DryRun);
        RegistryHelper.SetString(lm, instancePath, "Service", service, device.DryRun);
        RegistryHelper.SetString(lm, instancePath, "Driver", $@"{WindowsPnPGuids.DiskDriveSetupClass}\0000", device.DryRun);
        RegistryHelper.SetString(lm, instancePath, "ParentIdPrefix", device.EffectiveParentIdPrefix, device.DryRun);
        RegistryHelper.DeleteOptionalValue(lm, instancePath, "LocationInformation", device.DryRun);
        RegistryHelper.SetOptionalMultiString(lm, instancePath, "LocationPaths",
            DeviceIdentityBuilder.BuildUsbLocationPaths(device), device.DryRun);
        RegistryHelper.SetMultiString(lm, instancePath, "CompatibleIDs",
            DeviceIdentityBuilder.BuildUsbStorCompatibleIds(), device.DryRun);
        RegistryHelper.SetMultiString(lm, instancePath, "HardwareID",
        [
            $@"USBSTOR\{device.UsbStorFamilyName}",
            $@"USBSTOR\{device.UsbStorFamilyName}\{instance}"
        ], device.DryRun);

        details.Add(instancePath);
    }

    private static void WriteScsiEnum(RegistryKey lm, string prefix, VirtualUsbDevice device, List<string> details)
    {
        var instance = device.EffectiveScsiInstanceName;
        var instancePath = $@"{prefix}\Enum\SCSI\{device.ScsiFamilyName}\{instance}";

        RegistryHelper.SetString(lm, instancePath, "ClassGUID", WindowsPnPGuids.DiskDriveSetupClass, device.DryRun);
        RegistryHelper.SetString(lm, instancePath, "ContainerID", device.ContainerId.ToString("B").ToUpperInvariant(), device.DryRun);
        RegistryHelper.SetString(lm, instancePath, "DeviceDesc", DeviceIdentityBuilder.BuildScsiDeviceDesc(device), device.DryRun);
        RegistryHelper.SetString(lm, instancePath, "FriendlyName", device.ProductName, device.DryRun);
        RegistryHelper.SetString(lm, instancePath, "Service", "UASPStor", device.DryRun);
        RegistryHelper.SetString(lm, instancePath, "Driver", $@"{WindowsPnPGuids.DiskDriveSetupClass}\0000", device.DryRun);
        RegistryHelper.SetMultiString(lm, instancePath, "HardwareID",
        [
            $@"SCSI\{device.ScsiFamilyName}",
            $@"SCSI\{device.ScsiFamilyName}\{instance}"
        ], device.DryRun);
        RegistryHelper.SetMultiString(lm, instancePath, "LocationPaths",
            DeviceIdentityBuilder.BuildScsiLocationPaths(device), device.DryRun);

        details.Add(instancePath);
    }

    private static void WriteWpdEnum(RegistryKey lm, string prefix, VirtualUsbDevice device, List<string> details)
    {
        var subKey = device.EffectiveWpdEnumSubKey;
        var instancePath = $@"{prefix}\Enum\SWD\WPDBUSENUM\{subKey}";

        RegistryHelper.SetString(lm, instancePath, "ClassGUID", WindowsPnPGuids.UsbSetupClass, device.DryRun);
        RegistryHelper.SetString(lm, instancePath, "ContainerID", device.ContainerId.ToString("B").ToUpperInvariant(), device.DryRun);
        RegistryHelper.SetString(lm, instancePath, "DeviceDesc", DeviceIdentityBuilder.BuildWpdDeviceDesc(device), device.DryRun);
        RegistryHelper.SetString(lm, instancePath, "FriendlyName", device.ProductName, device.DryRun);
        RegistryHelper.SetString(lm, instancePath, "Mfg", device.VendorName, device.DryRun);
        RegistryHelper.SetString(lm, instancePath, "Service", "WUDFWpdMtp", device.DryRun);
        RegistryHelper.SetMultiString(lm, instancePath, "HardwareID",
        [
            subKey,
            $@"SWD\WPDBUSENUM\{subKey}"
        ], device.DryRun);

        details.Add(instancePath);
    }

    private static void WritePortableDevicesCatalog(RegistryKey lm, VirtualUsbDevice device, List<string> details)
    {
        const string root = @"SOFTWARE\Microsoft\Windows Portable Devices\Devices";
        var keyName = DeviceIdentityBuilder.BuildPortableDevicesKey(device);
        var path = $@"{root}\{keyName}";

        RegistryHelper.SetString(lm, path, "DeviceInstanceId", device.UsbDeviceInstanceId, device.DryRun);
        RegistryHelper.SetString(lm, path, "DeviceID", device.UsbDeviceInstanceId, device.DryRun);
        RegistryHelper.SetString(lm, path, "FriendlyName", device.ProductName, device.DryRun);
        RegistryHelper.SetString(lm, path, "Manufacturer", device.VendorName, device.DryRun);
        RegistryHelper.SetString(lm, path, "Mfg", device.VendorName, device.DryRun);
        RegistryHelper.SetString(lm, path, "Description", device.ProductName, device.DryRun);
        RegistryHelper.SetString(lm, path, "DeviceDesc", device.ProductName, device.DryRun);
        RegistryHelper.SetString(lm, path, "Model", device.ProductName, device.DryRun);
        RegistryHelper.SetString(lm, path, "ContainerId", device.ContainerId.ToString("B").ToUpperInvariant(), device.DryRun);

        details.Add(path);
    }

    private static void WriteUsbFlags(RegistryKey lm, string prefix, VirtualUsbDevice device, List<string> details)
    {
        var compactKey = DeviceIdentityBuilder.BuildUsbFlagsCompactKey(device);
        var compactPath = $@"{prefix}\Control\usbflags\{compactKey}";

        RegistryHelper.SetDword(lm, compactPath, "osvc", 0, device.DryRun);
        RegistryHelper.SetDword(lm, compactPath, "SkipContainerIdQuery", 0, device.DryRun);
        RegistryHelper.SetDword(lm, compactPath, "flgcaps", 16, device.DryRun);
        details.Add(compactPath);

        if (device.IgnoreHardwareSerial)
        {
            var ignoreKey = DeviceIdentityBuilder.BuildUsbFlagsIgnoreKey(device);
            var ignorePath = $@"{prefix}\Control\usbflags\{ignoreKey}";
            RegistryHelper.SetDword(lm, ignorePath, "osvc", 0, device.DryRun);
            details.Add(ignorePath);
        }
    }

    private static void WriteControlUsbStor(RegistryKey lm, string prefix, VirtualUsbDevice device, List<string> details)
    {
        if (device.Transport == DeviceTransportKind.MtpWpd)
        {
            return;
        }

        var keyName = $"{device.Vid.ToUpperInvariant()}{device.Pid.ToUpperInvariant()}";
        var path = $@"{prefix}\Control\usbstor\{keyName}";
        RegistryHelper.SetDword(lm, path, "osvc", 0, device.DryRun);
        details.Add(path);
    }

    private static void WriteDeviceContainer(RegistryKey lm, string prefix, VirtualUsbDevice device, List<string> details)
    {
        var containerId = device.ContainerId.ToString("B").ToUpperInvariant();
        var containerPath = $@"{prefix}\Control\DeviceContainers\{containerId}";
        var basePath = $@"{containerPath}\BaseContainers\{containerId}";
        var primaryInstance = device.Transport switch
        {
            DeviceTransportKind.MtpWpd => device.WpdDeviceInstanceId,
            DeviceTransportKind.UaspScsi => device.ScsiDeviceInstanceId,
            _ => device.UsbStorInstanceId
        };

        RegistryHelper.SetString(lm, containerPath, "ModelName", device.ProductName, device.DryRun);
        RegistryHelper.SetString(lm, containerPath, "Manufacturer", device.VendorName, device.DryRun);
        RegistryHelper.SetString(lm, basePath, "DeviceInstance", primaryInstance, device.DryRun);
        details.Add(containerPath);
    }

    private static void WriteUsbCoreDeviceClass(RegistryKey lm, string prefix, VirtualUsbDevice device, List<string> details)
    {
        var linkName =
            $"##?#USB#VID_{device.Vid}&PID_{device.Pid}#{device.SerialNumber}#{device.ContainerId:B}".ToUpperInvariant();
        var path = $@"{prefix}\Control\DeviceClasses\{WindowsPnPGuids.UsbDeviceInterface}\{linkName}";
        RegistryHelper.SetString(lm, path, "DeviceInstance", device.UsbDeviceInstanceId, device.DryRun);
        details.Add(path);
    }

    private static void WriteStorageDeviceClassLinks(RegistryKey lm, string prefix, VirtualUsbDevice device, List<string> details)
    {
        if (device.Transport == DeviceTransportKind.MtpWpd)
        {
            return;
        }

        var containerId = device.ContainerId.ToString("B").ToUpperInvariant();

        var diskLink =
            $"##?#USBSTOR#{device.UsbStorFamilyName}#{device.SerialNumber}&0#{containerId}"
                .ToUpperInvariant();
        var diskPath = $@"{prefix}\Control\DeviceClasses\{WindowsPnPGuids.DiskDriveSetupClass}\{diskLink}";
        RegistryHelper.SetString(lm, diskPath, "DeviceInstance", device.UsbStorInstanceId, device.DryRun);
        details.Add(diskPath);
    }

    private static void WriteDeviceMigration(
        RegistryKey lm,
        string prefix,
        VirtualUsbDevice device,
        List<string> details)
    {
        var migrationKey = DeviceIdentityBuilder.BuildDeviceMigrationKey(device.UsbDeviceInstanceId);
        RegistryHelper.WriteDeviceMigrationEntry(
            lm,
            $@"{prefix}\Control\DeviceMigration\Devices",
            migrationKey,
            device,
            device.DryRun,
            details);
    }

    private static void WriteServicesEnum(RegistryKey lm, string prefix, VirtualUsbDevice device, List<string> details)
    {
        if (device.Transport == DeviceTransportKind.MtpWpd)
        {
            return;
        }

        var serviceName = device.Transport == DeviceTransportKind.UaspScsi ? "UASPStor" : "USBSTOR";
        var instanceId = device.Transport == DeviceTransportKind.UaspScsi
            ? device.ScsiDeviceInstanceId
            : device.UsbStorInstanceId;

        RegistryHelper.AppendServiceEnumEntry(lm, prefix, serviceName, instanceId, device.DryRun, details);
    }

    private static void WriteMountedDevices(RegistryKey lm, VirtualUsbDevice device, List<string> details)
    {
        var letter = char.ToUpperInvariant(device.DriveLetter!.Trim().TrimEnd(':')[0]);
        var devicePath = DeviceIdentityBuilder.BuildMountedDevicesStorPath(device);

        RegistryHelper.SetBinary(lm, @"SYSTEM\MountedDevices", $@"\DosDevices\{letter}:", RegistryHelper.BuildUtf16DevicePath(devicePath), device.DryRun);
        details.Add($@"MountedDevices \DosDevices\{letter}:");

        if (!device.IncludeExtendedMountedDevices)
        {
            return;
        }

        RegistryHelper.SetBinary(lm, @"SYSTEM\MountedDevices", $@"\??\Volume{{{device.VolumeGuid:D}}}", RegistryHelper.BuildUtf16DevicePath(devicePath), device.DryRun);
        details.Add($@"MountedDevices Volume GUID {device.VolumeGuid:D}");

        if (!string.IsNullOrWhiteSpace(device.VolumeSerialNumber))
        {
            var vsn = device.VolumeSerialNumber.Trim().TrimStart('0', 'x', 'X').PadLeft(8, '0')[..8].ToUpperInvariant();
            var vsnVolume = $@"\??\Volume{vsn}";
            RegistryHelper.SetBinary(lm, @"SYSTEM\MountedDevices", vsnVolume, RegistryHelper.BuildUtf16DevicePath(devicePath), device.DryRun);
            details.Add($@"MountedDevices VSN {vsn}");
        }
    }

    private static void WritePnpDates(RegistryKey lm, string prefix, VirtualUsbDevice device, List<string> details)
    {
        var usbPath = $@"{prefix}\Enum\USB\{device.VidPidKey}\{device.SerialNumber}";
        WritePnpDateBlock(lm, usbPath, device);

        if (device.Transport != DeviceTransportKind.MtpWpd)
        {
            var storPath = $@"{prefix}\Enum\USBSTOR\{device.UsbStorFamilyName}\{device.SerialNumber}&0";
            WritePnpDateBlock(lm, storPath, device);
        }

        if (device.Transport == DeviceTransportKind.UaspScsi)
        {
            var scsiPath = $@"{prefix}\Enum\SCSI\{device.ScsiFamilyName}\{device.EffectiveScsiInstanceName}";
            WritePnpDateBlock(lm, scsiPath, device);
        }

        if (device.Transport == DeviceTransportKind.MtpWpd)
        {
            var wpdPath = $@"{prefix}\Enum\SWD\WPDBUSENUM\{device.EffectiveWpdEnumSubKey}";
            WritePnpDateBlock(lm, wpdPath, device);
        }

        details.Add($"PnP DevProperties 0064-0067 ({prefix})");
    }

    private static void WritePnpDateBlock(RegistryKey lm, string instancePath, VirtualUsbDevice device)
    {
        RegistryHelper.SetFileTimeProperty(lm, instancePath, "0064", device.LastConnectedUtc, device.DryRun);
        RegistryHelper.SetFileTimeProperty(lm, instancePath, "0065", device.FirstConnectedUtc, device.DryRun);
        RegistryHelper.SetFileTimeProperty(lm, instancePath, "0066", device.LastConnectedUtc, device.DryRun);

        if (device.LastDisconnectedUtc.HasValue)
        {
            RegistryHelper.SetFileTimeProperty(lm, instancePath, "0067", device.LastDisconnectedUtc.Value, device.DryRun);
        }
    }
}
