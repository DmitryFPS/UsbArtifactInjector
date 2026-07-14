using Microsoft.Win32;
using UsbArtifactInjector.Models;

namespace UsbArtifactInjector.Services;

internal static class RegistryArtifactCleaner
{
    private static readonly string[] LegacyUpgradeMigrationRoots =
    [
        @"SYSTEM\Setup\Upgrade\PnP\CurrentControlSet\Control\DeviceMigration\Devices",
        @"SYSTEM\Setup\Upgrade\Pnp\CurrentControlSet\Control\DeviceMigration\Devices",
        @"SYSTEM\Setup\Upgrade\Control\DeviceMigration\Devices"
    ];

    public static int RemoveDeviceArtifacts(VirtualUsbDevice device, bool currentControlSetOnly = true)
    {
        var removed = 0;
        using var lm = Registry.LocalMachine;

        var prefixes = currentControlSetOnly
            ? new[] { RegistryHelper.CurrentControlSetPrefix() }
            : RegistryHelper.ResolveControlSetPrefixes(allControlSets: true).ToArray();

        foreach (var prefix in prefixes)
        {
            foreach (var path in RegistryArtifactPaths.EnumerateSubKeyPaths(device, prefix))
            {
                if (TryDeleteSubKey(lm, path))
                {
                    removed++;
                }
            }
        }

        foreach (var migrationKey in RegistryArtifactPaths.EnumerateLegacyDeviceMigrationKeys(device))
        {
            foreach (var root in LegacyUpgradeMigrationRoots)
            {
                if (TryDeleteSubKey(lm, $@"{root}\{migrationKey}"))
                {
                    removed++;
                }
            }
        }

        foreach (var valueName in RegistryArtifactPaths.EnumerateMountedDevicesValueNames(device, forCleanup: true))
        {
            if (TryDeleteMountedDevicesValue(lm, valueName))
            {
                removed++;
            }
        }

        return removed;
    }

    private static bool TryDeleteSubKey(RegistryKey root, string path)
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

    private static bool TryDeleteMountedDevicesValue(RegistryKey root, string valueName)
    {
        try
        {
            using var key = root.OpenSubKey(@"SYSTEM\MountedDevices", writable: true);
            if (key is null)
            {
                return false;
            }

            key.DeleteValue(valueName, throwOnMissingValue: false);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
