using System.Text;
using Microsoft.Win32;
using UsbArtifactInjector.Models;

namespace UsbArtifactInjector.Services;

public sealed class StaleArtifactCleanupReport
{
    public required int RemovedCount { get; init; }
    public required IReadOnlyList<string> Actions { get; init; }
    public string Summary => $"Removed {RemovedCount} stale artifact(s).";
}

/// <summary>
/// Removes leftover DeviceMigration, service Enum entries and other noise from prior injections/tests.
/// </summary>
public static class StaleArtifactCleaner
{
    private static readonly string[] UpgradeMigrationRoots =
    [
        @"SYSTEM\Setup\Upgrade\PnP\CurrentControlSet\Control\DeviceMigration\Devices",
        @"SYSTEM\Setup\Upgrade\Pnp\CurrentControlSet\Control\DeviceMigration\Devices",
        @"SYSTEM\Setup\Upgrade\Control\DeviceMigration\Devices"
    ];

    private static readonly string[] StaleMigrationMarkers =
    [
        "IntegrationTest",
        "Integration Test Device",
        "TST_",
        @"VID_0781&PID_5581",
        @"Disk&Ven_SanDisk&Prod_IntegrationTestDevic"
    ];

    private static readonly string[] InjectorDevicePathMarkers =
    [
        "USBSTOR",
        "IntegrationTest",
        "Integration Test Device",
        @"VID_0781&PID_5581",
        @"Disk&Ven_SanDisk&Prod_IntegrationTestDevic",
        "KingstonTechnology&Prod_DataTraveler"
    ];

    public static StaleArtifactCleanupReport Run(
        bool removeInjectorMigrationEntries = false,
        bool removeInjectorMountedDevices = false)
    {
        var actions = new List<string>();
        using var lm = Registry.LocalMachine;

        RemoveMatchingDeviceMigration(lm, $@"{RegistryHelper.CurrentControlSetPrefix()}\Control\DeviceMigration\Devices", actions, removeInjectorMigrationEntries);
        foreach (var root in UpgradeMigrationRoots)
        {
            RemoveMatchingDeviceMigration(lm, root, actions, removeInjectorMigrationEntries);
        }

        RemoveBogusDeviceMigrationUsbKey(lm, actions);
        CleanServiceEnum(lm, @"SYSTEM\CurrentControlSet\Services\UASPStor\Enum", "IntegrationTest", actions);
        RemoveEnumTrees(lm, actions);
        RemoveMatchingDeviceClasses(lm, actions);
        RemoveMatchingDeviceContainers(lm, actions);

        if (removeInjectorMountedDevices)
        {
            RemoveInjectorMountedDevices(lm, actions);
            RemoveInjectorProfileMountPoints(actions);
            RemoveDuplicateKingstonDeviceContainers(lm, actions);
        }

        RemoveMisleadingProductLocationInformation(lm, actions);
        RepairInvalidUsbHardwareIds(lm, actions);
        RepairUsbDeviewCompatibility(lm, actions);

        return new StaleArtifactCleanupReport
        {
            RemovedCount = actions.Count,
            Actions = actions
        };
    }

    private static void RemoveMatchingDeviceMigration(RegistryKey lm, string rootPath, List<string> actions, bool removeInjectorMigrationEntries)
    {
        using var root = lm.OpenSubKey(rootPath, writable: true);
        if (root is null)
        {
            return;
        }

        foreach (var name in root.GetSubKeyNames().ToArray())
        {
            if (!ShouldRemoveMigrationKey(root, name, removeInjectorMigrationEntries))
            {
                continue;
            }

            try
            {
                root.DeleteSubKeyTree(name, throwOnMissingSubKey: false);
                actions.Add($"DeviceMigration: {rootPath}\\{name}");
            }
            catch (Exception ex)
            {
                actions.Add($"FAILED DeviceMigration {name}: {ex.Message}");
            }
        }
    }

    private static bool ShouldRemoveMigrationKey(RegistryKey migrationRoot, string name, bool removeInjectorMigrationEntries)
    {
        if (IsStaleMigrationKey(name))
        {
            return true;
        }

        if (!removeInjectorMigrationEntries)
        {
            return false;
        }

        if (!name.StartsWith("USB#", StringComparison.OrdinalIgnoreCase)
            && !name.StartsWith("USBSTOR#", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        using var key = migrationRoot.OpenSubKey(name);
        var friendlyName = key?.GetValue("FriendlyName")?.ToString();
        return !string.IsNullOrWhiteSpace(friendlyName);
    }

    private static bool IsStaleMigrationKey(string name) =>
        name.Equals("USB", StringComparison.OrdinalIgnoreCase)
        || StaleMigrationMarkers.Any(marker => name.Contains(marker, StringComparison.OrdinalIgnoreCase));

    private static void RemoveBogusDeviceMigrationUsbKey(RegistryKey lm, List<string> actions)
    {
        var path = $@"{RegistryHelper.CurrentControlSetPrefix()}\Control\DeviceMigration\Devices\USB";
        try
        {
            using var key = lm.OpenSubKey(path);
            if (key is null)
            {
                return;
            }

            if (key.GetValueNames().Length == 0 && key.GetSubKeyNames().Length == 0)
            {
                lm.DeleteSubKeyTree(path, throwOnMissingSubKey: false);
                actions.Add($"DeviceMigration: empty key {path}");
            }
        }
        catch (Exception ex)
        {
            actions.Add($"FAILED bogus USB migration key: {ex.Message}");
        }
    }

    private static void CleanServiceEnum(RegistryKey lm, string enumPath, string marker, List<string> actions)
    {
        using var key = lm.OpenSubKey(enumPath, writable: true);
        if (key is null)
        {
            return;
        }

        var removed = 0;
        foreach (var valueName in key.GetValueNames())
        {
            if (valueName is "Count" or "NextInstance")
            {
                continue;
            }

            var value = key.GetValue(valueName)?.ToString();
            if (value is not null && value.Contains(marker, StringComparison.OrdinalIgnoreCase))
            {
                key.DeleteValue(valueName, throwOnMissingValue: false);
                removed++;
                actions.Add($"{enumPath}: {valueName}={value}");
            }
        }

        if (removed == 0)
        {
            return;
        }

        var instanceCount = key.GetValueNames().Count(static n => int.TryParse(n, out _));
        key.SetValue("Count", instanceCount, RegistryValueKind.DWord);
        key.SetValue("NextInstance", instanceCount, RegistryValueKind.DWord);
    }

    private static void RemoveEnumTrees(RegistryKey lm, List<string> actions)
    {
        var prefix = RegistryHelper.CurrentControlSetPrefix();
        var paths =
            new[]
            {
                $@"{prefix}\Enum\SCSI\Disk&Ven_SanDisk&Prod_IntegrationTestDevic&Rev_1.00",
                $@"{prefix}\Enum\USBSTOR\Disk&Ven_SanDisk&Prod_IntegrationTestDevic&Rev_1.00"
            };

        foreach (var path in paths)
        {
            if (TryDeleteTree(lm, path))
            {
                actions.Add($"Enum: {path}");
            }
        }
    }

    private static void RemoveMatchingDeviceClasses(RegistryKey lm, List<string> actions)
    {
        var prefix = $@"{RegistryHelper.CurrentControlSetPrefix()}\Control\DeviceClasses";
        using var root = lm.OpenSubKey(prefix);
        if (root is null)
        {
            return;
        }

        foreach (var classGuid in root.GetSubKeyNames())
        {
            using var classKey = root.OpenSubKey(classGuid, writable: true);
            if (classKey is null)
            {
                continue;
            }

            foreach (var linkName in classKey.GetSubKeyNames().ToArray())
            {
                if (!linkName.Contains("IntegrationTest", StringComparison.OrdinalIgnoreCase)
                    && !linkName.Contains(@"VID_0781&PID_5581", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                try
                {
                    classKey.DeleteSubKeyTree(linkName, throwOnMissingSubKey: false);
                    actions.Add($"DeviceClasses: {classGuid}\\{linkName}");
                }
                catch (Exception ex)
                {
                    actions.Add($"FAILED DeviceClasses {linkName}: {ex.Message}");
                }
            }
        }
    }

    private static void RemoveMatchingDeviceContainers(RegistryKey lm, List<string> actions)
    {
        var path = $@"{RegistryHelper.CurrentControlSetPrefix()}\Control\DeviceContainers";
        using var root = lm.OpenSubKey(path, writable: true);
        if (root is null)
        {
            return;
        }

        foreach (var containerId in root.GetSubKeyNames().ToArray())
        {
            using var container = root.OpenSubKey(containerId);
            var model = container?.GetValue("ModelName")?.ToString();
            var manufacturer = container?.GetValue("Manufacturer")?.ToString();
            if (!string.Equals(model, "Integration Test Device", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(manufacturer, "SanDisk", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (model?.Contains("Integration Test", StringComparison.OrdinalIgnoreCase) != true)
            {
                continue;
            }

            try
            {
                root.DeleteSubKeyTree(containerId, throwOnMissingSubKey: false);
                actions.Add($"DeviceContainers: {containerId}");
            }
            catch (Exception ex)
            {
                actions.Add($"FAILED DeviceContainers {containerId}: {ex.Message}");
            }
        }
    }

    private static void RemoveInjectorMountedDevices(RegistryKey lm, List<string> actions)
    {
        using var key = lm.OpenSubKey(@"SYSTEM\MountedDevices", writable: true);
        if (key is null)
        {
            return;
        }

        foreach (var valueName in key.GetValueNames().ToArray())
        {
            var bytes = key.GetValue(valueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames) as byte[];
            if (bytes is null || !IsInjectorMountedDevicesValue(valueName, bytes))
            {
                continue;
            }

            try
            {
                key.DeleteValue(valueName, throwOnMissingValue: false);
                actions.Add($"MountedDevices: {valueName}");
            }
            catch (Exception ex)
            {
                actions.Add($"FAILED MountedDevices {valueName}: {ex.Message}");
            }
        }
    }

    internal static bool IsInjectorMountedDevicesValue(string valueName, byte[] data)
    {
        if (ContainsInjectorDevicePath(data))
        {
            return true;
        }

        if (valueName.Contains("Volume{", StringComparison.OrdinalIgnoreCase)
            && data.Length == 12
            && BitConverter.ToUInt32(data, 0) != 0
            && BitConverter.ToUInt64(data, 4) == 0)
        {
            return true;
        }

        return valueName.StartsWith(@"\??\Volume", StringComparison.OrdinalIgnoreCase)
               && !valueName.Contains('{', StringComparison.Ordinal)
               && data.Length >= 20
               && data.Length % 2 == 0;
    }

    private static bool ContainsInjectorDevicePath(byte[] data)
    {
        if (data.Length < 20 || data.Length % 2 != 0)
        {
            return false;
        }

        var path = Encoding.Unicode.GetString(data).TrimEnd('\0');
        return InjectorDevicePathMarkers.Any(marker =>
            path.Contains(marker, StringComparison.OrdinalIgnoreCase));
    }

    private static void RemoveInjectorProfileMountPoints(List<string> actions)
    {
        var sid = WindowsIdentityHelper.CurrentUserSid();
        using var users = Registry.Users;
        using var profile = users.OpenSubKey(sid, writable: true);
        if (profile is null)
        {
            return;
        }

        var mountRoot = @"Software\Microsoft\Windows\CurrentVersion\Explorer\MountPoints2";
        using var root = profile.OpenSubKey(mountRoot, writable: true);
        if (root is null)
        {
            return;
        }

        foreach (var name in root.GetSubKeyNames().ToArray())
        {
            if (name is "CPC")
            {
                RemoveProfileVolumeGuids(root.OpenSubKey(name, writable: true), actions, $@"HKU\{sid}\{mountRoot}\CPC");
                continue;
            }

            if (!ShouldRemoveProfileMountPoint(root, name))
            {
                continue;
            }

            try
            {
                root.DeleteSubKeyTree(name, throwOnMissingSubKey: false);
                actions.Add($@"MountPoints2: HKU\{sid}\{mountRoot}\{name}");
            }
            catch (Exception ex)
            {
                actions.Add($"FAILED MountPoints2 {name}: {ex.Message}");
            }
        }
    }

    private static void RemoveProfileVolumeGuids(RegistryKey? cpcRoot, List<string> actions, string prefix)
    {
        if (cpcRoot is null)
        {
            return;
        }

        using var volumeRoot = cpcRoot.OpenSubKey("Volume", writable: true);
        if (volumeRoot is null)
        {
            return;
        }

        foreach (var name in volumeRoot.GetSubKeyNames().ToArray())
        {
            if (!ShouldRemoveProfileMountPoint(volumeRoot, name))
            {
                continue;
            }

            try
            {
                volumeRoot.DeleteSubKeyTree(name, throwOnMissingSubKey: false);
                actions.Add($@"MountPoints2: {prefix}\Volume\{name}");
            }
            catch (Exception ex)
            {
                actions.Add($"FAILED MountPoints2 CPC {name}: {ex.Message}");
            }
        }
    }

    private static bool ShouldRemoveProfileMountPoint(RegistryKey root, string name)
    {
        if (name is "T:" or "U:" or "E:" or "F:" or "G:" or "H:")
        {
            using var key = root.OpenSubKey(name);
            var label = key?.GetValue("_LabelFromReg")?.ToString();
            return label is "Integration Test Device"
                   or "DataTraveler G3 4GB"
                   or "DataTraveler 2.0 (2GB)"
                   or "DataTraveler Micro";
        }

        if (!name.StartsWith('{') || !name.EndsWith('}'))
        {
            return false;
        }

        using var guidKey = root.OpenSubKey(name);
        var guidLabel = guidKey?.GetValue("_LabelFromReg")?.ToString();
        return guidLabel is "Integration Test Device"
               or "DataTraveler G3 4GB"
               or "DataTraveler 2.0 (2GB)"
               or "DataTraveler Micro";
    }

    private static void RemoveDuplicateKingstonDeviceContainers(RegistryKey lm, List<string> actions)
    {
        foreach (var containerId in new[] { "{B2C502C9-D2E3-43E9-A9A6-EE50D8D1B8F5}" })
        {
            var path = $@"{RegistryHelper.CurrentControlSetPrefix()}\Control\DeviceContainers\{containerId}";
            if (TryDeleteTree(lm, path))
            {
                actions.Add($"DeviceContainers duplicate: {containerId}");
            }
        }
    }

    private static void RepairInvalidUsbHardwareIds(RegistryKey lm, List<string> actions)
    {
        var prefix = RegistryHelper.CurrentControlSetPrefix();
        RepairInvalidUsbHardwareIds(lm, $@"{prefix}\Enum\USB", actions);
    }

    private static void RepairInvalidUsbHardwareIds(RegistryKey lm, string enumRoot, List<string> actions)
    {
        using var root = lm.OpenSubKey(enumRoot, writable: false);
        if (root is null)
        {
            return;
        }

        foreach (var family in root.GetSubKeyNames())
        {
            if (!family.StartsWith("VID_", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            using var familyKey = root.OpenSubKey(family);
            if (familyKey is null)
            {
                continue;
            }

            foreach (var instance in familyKey.GetSubKeyNames())
            {
                var instancePath = $@"{enumRoot}\{family}\{instance}";
                using var instanceKey = lm.OpenSubKey(instancePath, writable: true);
                if (instanceKey is null)
                {
                    continue;
                }

                var hardwareIds = instanceKey.GetValue("HardwareID") as string[];
                if (!DeviceIdentityBuilder.IsInvalidUsbHardwareIdList(hardwareIds))
                {
                    continue;
                }

                if (!TryParseVidPid(family, out var vid, out var pid))
                {
                    continue;
                }

                var revision = ReadRevisionFromUsbStor(lm, vid, pid, instance) ?? "1.00";
                var stub = new VirtualUsbDevice
                {
                    Vid = vid,
                    Pid = pid,
                    VendorName = "Device",
                    ProductName = "Device",
                    SerialNumber = instance,
                    Transport = DeviceTransportKind.MassStorage,
                    Revision = revision
                };

                try
                {
                    instanceKey.SetValue("HardwareID", DeviceIdentityBuilder.BuildUsbHardwareIds(stub), RegistryValueKind.MultiString);
                    if (instanceKey.GetValue("Driver") is null)
                    {
                        instanceKey.SetValue("Driver", DeviceIdentityBuilder.BuildUsbDriverValue(stub), RegistryValueKind.String);
                    }

                    if (instanceKey.GetValue("ConfigFlags") is null)
                    {
                        instanceKey.SetValue("ConfigFlags", 0, RegistryValueKind.DWord);
                    }

                    actions.Add($"USB HardwareID repaired: {instancePath}");
                }
                catch (Exception ex)
                {
                    actions.Add($"FAILED USB HardwareID {instancePath}: {ex.Message}");
                }
            }
        }
    }

    private static bool TryParseVidPid(string familyName, out string vid, out string pid)
    {
        vid = pid = "";
        var parts = familyName.Split('&', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length < 2)
        {
            return false;
        }

        if (!parts[0].StartsWith("VID_", StringComparison.OrdinalIgnoreCase)
            || !parts[1].StartsWith("PID_", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        vid = parts[0]["VID_".Length..].ToUpperInvariant();
        pid = parts[1]["PID_".Length..].ToUpperInvariant();
        return vid.Length == 4 && pid.Length == 4;
    }

    private static string? ReadRevisionFromUsbStor(RegistryKey lm, string vid, string pid, string serial)
    {
        using var root = lm.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\USBSTOR");
        if (root is null)
        {
            return null;
        }

        foreach (var family in root.GetSubKeyNames())
        {
            if (!family.Contains("Rev_", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            using var familyKey = root.OpenSubKey(family);
            if (familyKey?.OpenSubKey($"{serial}&0") is null)
            {
                continue;
            }

            var revIndex = family.LastIndexOf("Rev_", StringComparison.OrdinalIgnoreCase);
            if (revIndex < 0)
            {
                return null;
            }

            return family[(revIndex + "Rev_".Length)..];
        }

        _ = vid;
        _ = pid;
        return null;
    }

    private static void RepairUsbDeviewCompatibility(RegistryKey lm, List<string> actions)
    {
        var prefix = RegistryHelper.CurrentControlSetPrefix();
        RepairUsbDeviewCompatibility(lm, $@"{prefix}\Enum\USB", actions);
        RepairUsbDeviewCompatibility(lm, $@"{prefix}\Enum\USBSTOR", actions, usbStorRoot: true);
    }

    private static void RepairUsbDeviewCompatibility(
        RegistryKey lm,
        string enumRoot,
        List<string> actions,
        bool usbStorRoot = false)
    {
        using var root = lm.OpenSubKey(enumRoot, writable: false);
        if (root is null)
        {
            return;
        }

        foreach (var family in root.GetSubKeyNames())
        {
            using var familyKey = root.OpenSubKey(family);
            if (familyKey is null)
            {
                continue;
            }

            foreach (var instance in familyKey.GetSubKeyNames())
            {
                var instancePath = $@"{enumRoot}\{family}\{instance}";
                using var instanceKey = lm.OpenSubKey(instancePath, writable: true);
                if (instanceKey is null)
                {
                    continue;
                }

                if (usbStorRoot)
                {
                    RepairMassStorageLocationPaths(instanceKey, instancePath, actions);
                    RepairUsbStorLocationInformation(instanceKey, instancePath, actions);
                    continue;
                }

                var service = instanceKey.GetValue("Service")?.ToString();
                if (!DeviceIdentityBuilder.IsUsbDeviewMassStorageService(service))
                {
                    continue;
                }

                var serial = instance;
                if (!DeviceIdentityBuilder.LooksLikeHardwareSerial(serial))
                {
                    continue;
                }

                var stub = BuildRepairStub(family, serial);
                RepairMassStorageLocationPaths(instanceKey, instancePath, actions);
                RepairUsbCapabilities(instanceKey, instancePath, serial, actions);
                RepairMassStorageLocationInformation(instanceKey, instancePath, stub, actions);
                RepairUsbEnumMassStorageLayer(instanceKey, instancePath, stub, actions);
            }
        }
    }

    private static VirtualUsbDevice BuildRepairStub(string family, string serial)
    {
        _ = TryParseVidPid(family, out var vid, out var pid);
        return new VirtualUsbDevice
        {
            Vid = vid,
            Pid = pid,
            VendorName = "Device",
            ProductName = "Device",
            SerialNumber = serial,
            Transport = DeviceTransportKind.MassStorage,
            Revision = "1.00"
        };
    }

    private static void RepairUsbStorLocationInformation(
        RegistryKey instanceKey,
        string instancePath,
        List<string> actions)
    {
        if (instanceKey.GetValue("LocationInformation") is null)
        {
            return;
        }

        try
        {
            instanceKey.DeleteValue("LocationInformation", throwOnMissingValue: false);
            actions.Add($"USBSTOR LocationInformation removed: {instancePath}");
        }
        catch (Exception ex)
        {
            actions.Add($"FAILED USBSTOR LocationInformation {instancePath}: {ex.Message}");
        }
    }

    private static void RepairUsbEnumMassStorageLayer(
        RegistryKey instanceKey,
        string instancePath,
        VirtualUsbDevice stub,
        List<string> actions)
    {
        try
        {
            var expectedDesc = DeviceIdentityBuilder.BuildUsbEnumDeviceDesc(stub);
            var currentDesc = instanceKey.GetValue("DeviceDesc")?.ToString();
            if (!string.Equals(currentDesc, expectedDesc, StringComparison.OrdinalIgnoreCase))
            {
                instanceKey.SetValue("DeviceDesc", expectedDesc, RegistryValueKind.String);
                actions.Add($"USB DeviceDesc normalized: {instancePath}");
            }

            var expectedMfg = DeviceIdentityBuilder.BuildUsbEnumMfg(stub);
            var currentMfg = instanceKey.GetValue("Mfg")?.ToString();
            if (!string.Equals(currentMfg, expectedMfg, StringComparison.OrdinalIgnoreCase))
            {
                instanceKey.SetValue("Mfg", expectedMfg, RegistryValueKind.String);
                actions.Add($"USB Mfg normalized: {instancePath}");
            }

            if (instanceKey.GetValue("FriendlyName") is not null)
            {
                instanceKey.DeleteValue("FriendlyName", throwOnMissingValue: false);
                actions.Add($"USB FriendlyName removed: {instancePath}");
            }

            if (instanceKey.GetValue("ParentIdPrefix") is not null)
            {
                instanceKey.DeleteValue("ParentIdPrefix", throwOnMissingValue: false);
                actions.Add($"USB ParentIdPrefix removed: {instancePath}");
            }

            var expectedAddress = DeviceIdentityBuilder.BuildUsbHubPortNumber(stub);
            if (instanceKey.GetValue("Address") is not int currentAddress || currentAddress != expectedAddress)
            {
                if (!DeviceIdentityBuilder.IsWindowsPortHubLocationInformation(
                        instanceKey.GetValue("LocationInformation")?.ToString()))
                {
                    instanceKey.SetValue("Address", expectedAddress, RegistryValueKind.DWord);
                    actions.Add($"USB Address set: {instancePath} -> {expectedAddress}");
                }
            }
        }
        catch (Exception ex)
        {
            actions.Add($"FAILED USB enum mass-storage layer {instancePath}: {ex.Message}");
        }
    }

    private static void RepairMassStorageLocationInformation(
        RegistryKey instanceKey,
        string instancePath,
        VirtualUsbDevice stub,
        List<string> actions)
    {
        var current = instanceKey.GetValue("LocationInformation")?.ToString();
        if (DeviceIdentityBuilder.IsWindowsPortHubLocationInformation(current))
        {
            return;
        }

        var replacement = DeviceIdentityBuilder.BuildLocationInformation(stub);
        if (string.Equals(current, replacement, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        try
        {
            instanceKey.SetValue("LocationInformation", replacement, RegistryValueKind.String);
            actions.Add($"LocationInformation Port/Hub: {instancePath} -> {replacement}");
        }
        catch (Exception ex)
        {
            actions.Add($"FAILED LocationInformation {instancePath}: {ex.Message}");
        }
    }

    private static void RepairMassStorageLocationPaths(RegistryKey instanceKey, string instancePath, List<string> actions)
    {
        if (instanceKey.GetValue("LocationPaths") is null)
        {
            return;
        }

        try
        {
            instanceKey.DeleteValue("LocationPaths", throwOnMissingValue: false);
            actions.Add($"LocationPaths removed (USBDeview Hub/Port): {instancePath}");
        }
        catch (Exception ex)
        {
            actions.Add($"FAILED LocationPaths {instancePath}: {ex.Message}");
        }
    }

    private static void RepairUsbCapabilities(RegistryKey instanceKey, string instancePath, string serial, List<string> actions)
    {
        var expected = DeviceIdentityBuilder.DevCapSurpriseRemovalOk
                       | DeviceIdentityBuilder.DevCapUniqueId
                       | DeviceIdentityBuilder.DevCapRemovable;
        var current = instanceKey.GetValue("Capabilities");
        if (current is int value && value == expected)
        {
            return;
        }

        try
        {
            instanceKey.SetValue("Capabilities", expected, RegistryValueKind.DWord);
            actions.Add($"USB Capabilities UniqueID: {instancePath} ({serial})");
        }
        catch (Exception ex)
        {
            actions.Add($"FAILED USB Capabilities {instancePath}: {ex.Message}");
        }
    }

    private static void RemoveMisleadingProductLocationInformation(RegistryKey lm, List<string> actions)
    {
        var prefix = RegistryHelper.CurrentControlSetPrefix();
        RemoveMisleadingProductLocationInformation(lm, $@"{prefix}\Enum\USBSTOR", actions);
    }

    private static void RemoveMisleadingProductLocationInformation(RegistryKey lm, string enumRoot, List<string> actions)
    {
        using var root = lm.OpenSubKey(enumRoot, writable: false);
        if (root is null)
        {
            return;
        }

        foreach (var family in root.GetSubKeyNames())
        {
            using var familyKey = root.OpenSubKey(family);
            if (familyKey is null)
            {
                continue;
            }

            foreach (var instance in familyKey.GetSubKeyNames())
            {
                var instancePath = $@"{enumRoot}\{family}\{instance}";
                using var instanceKey = lm.OpenSubKey(instancePath, writable: true);
                if (instanceKey is null || instanceKey.GetValue("LocationInformation") is null)
                {
                    continue;
                }

                try
                {
                    instanceKey.DeleteValue("LocationInformation", throwOnMissingValue: false);
                    actions.Add($"USBSTOR LocationInformation removed: {instancePath}");
                }
                catch (Exception ex)
                {
                    actions.Add($"FAILED USBSTOR LocationInformation {instancePath}: {ex.Message}");
                }
            }
        }
    }

    private static bool TryDeleteTree(RegistryKey root, string path)
    {
        try
        {
            root.DeleteSubKeyTree(path, throwOnMissingSubKey: false);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static string FormatReport(StaleArtifactCleanupReport report)
    {
        var sb = new StringBuilder();
        sb.AppendLine(report.Summary);
        foreach (var action in report.Actions)
        {
            sb.AppendLine("  " + action);
        }

        return sb.ToString();
    }
}
