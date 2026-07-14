using System.Text;
using Microsoft.Win32;
using UsbArtifactInjector.Models;

namespace UsbArtifactInjector.Services;

internal static class RegistryHelper
{
    private const string DeviceDatesPropertySet = @"Properties\{83da6326-97a6-4088-9453-a1923f573b29}";

    public static IReadOnlyList<string> GetControlSets()
    {
        var sets = new List<string>();
        using var system = Registry.LocalMachine.OpenSubKey(@"SYSTEM");
        if (system is null)
        {
            return ["CurrentControlSet"];
        }

        foreach (var name in system.GetSubKeyNames())
        {
            if (name.StartsWith("ControlSet", StringComparison.OrdinalIgnoreCase)
                && name.Length == 12
                && int.TryParse(name.AsSpan(10), out _))
            {
                sets.Add(name);
            }
        }

        if (sets.Count == 0)
        {
            sets.Add("CurrentControlSet");
        }

        return sets.OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static string CurrentControlSetPrefix()
    {
        var select = Registry.LocalMachine.OpenSubKey(@"SYSTEM\Select");
        var current = select?.GetValue("Current");
        if (current is int n && n > 0)
        {
            return $@"SYSTEM\ControlSet{ n.ToString("000", System.Globalization.CultureInfo.InvariantCulture) }";
        }

        return @"SYSTEM\CurrentControlSet";
    }

    public static IEnumerable<string> ResolveControlSetPrefixes(bool allControlSets)
    {
        if (!allControlSets)
        {
            yield return CurrentControlSetPrefix();
            yield break;
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var set in GetControlSets())
        {
            var prefix = $@"SYSTEM\{set}";
            if (seen.Add(prefix))
            {
                yield return prefix;
            }
        }
    }

    public static void AppendServiceEnumEntry(
        RegistryKey root,
        string prefix,
        string serviceName,
        string instanceId,
        bool dryRun,
        List<string> details)
    {
        var enumPath = $@"{prefix}\Services\{serviceName}\Enum";
        if (dryRun)
        {
            details.Add(enumPath);
            return;
        }

        using var key = root.CreateSubKey(enumPath, true);
        var count = key.GetValue("Count") is int existing ? existing : 0;
        for (var i = 0; i < count; i++)
        {
            var existingId = key.GetValue(i.ToString())?.ToString();
            if (string.Equals(existingId, instanceId, StringComparison.OrdinalIgnoreCase))
            {
                details.Add($"{enumPath} (already listed)");
                return;
            }
        }

        key.SetValue(count.ToString(), instanceId, RegistryValueKind.String);
        key.SetValue("Count", count + 1, RegistryValueKind.DWord);
        key.SetValue("NextInstance", count + 1, RegistryValueKind.DWord);
        details.Add($"{enumPath}[{count}]={instanceId}");
    }

    public static void WriteDeviceMigrationEntry(
        RegistryKey root,
        string migrationRoot,
        string migrationKey,
        VirtualUsbDevice device,
        bool dryRun,
        List<string> details)
    {
        var path = $@"{migrationRoot}\{migrationKey}";
        SetString(root, path, "ContainerId", device.ContainerId.ToString("B").ToUpperInvariant(), dryRun);
        SetString(root, path, "FriendlyName", device.ProductName, dryRun);
        SetString(root, path, "Description", device.ProductName, dryRun);
        SetBinary(
            root,
            path,
            "LastPresentDate",
            BitConverter.GetBytes(device.LastConnectedUtc.UtcDateTime.ToFileTimeUtc()),
            dryRun);
        details.Add(path);
    }

    public static void SetString(RegistryKey root, string subPath, string name, string value, bool dryRun)
    {
        if (dryRun)
        {
            return;
        }

        using var key = root.CreateSubKey(subPath, true);
        key.SetValue(name, value, RegistryValueKind.String);
    }

    public static void SetOptionalString(RegistryKey root, string subPath, string name, string value, bool dryRun)
    {
        if (dryRun)
        {
            return;
        }

        using var key = root.CreateSubKey(subPath, true);
        if (string.IsNullOrEmpty(value))
        {
            key.DeleteValue(name, throwOnMissingValue: false);
            return;
        }

        key.SetValue(name, value, RegistryValueKind.String);
    }

    public static void DeleteOptionalValue(RegistryKey root, string subPath, string name, bool dryRun)
    {
        if (dryRun)
        {
            return;
        }

        using var key = root.OpenSubKey(subPath, writable: true);
        key?.DeleteValue(name, throwOnMissingValue: false);
    }

    public static void SetMultiString(RegistryKey root, string subPath, string name, string[] values, bool dryRun)
    {
        if (dryRun)
        {
            return;
        }

        using var key = root.CreateSubKey(subPath, true);
        key.SetValue(name, values, RegistryValueKind.MultiString);
    }

    public static void SetOptionalMultiString(RegistryKey root, string subPath, string name, string[] values, bool dryRun)
    {
        if (dryRun)
        {
            return;
        }

        using var key = root.CreateSubKey(subPath, true);
        if (values.Length == 0)
        {
            key.DeleteValue(name, throwOnMissingValue: false);
            return;
        }

        key.SetValue(name, values, RegistryValueKind.MultiString);
    }

    public static void SetBinary(RegistryKey root, string subPath, string name, byte[] value, bool dryRun)
    {
        if (dryRun)
        {
            return;
        }

        using var key = root.CreateSubKey(subPath, true);
        key.SetValue(name, value, RegistryValueKind.Binary);
    }

    public static void SetDword(RegistryKey root, string subPath, string name, int value, bool dryRun)
    {
        if (dryRun)
        {
            return;
        }

        using var key = root.CreateSubKey(subPath, true);
        key.SetValue(name, value, RegistryValueKind.DWord);
    }

    public static void SetFileTimeProperty(
        RegistryKey root,
        string instancePath,
        string propertyId,
        DateTimeOffset timestamp,
        bool dryRun)
    {
        var path = $@"{instancePath}\{DeviceDatesPropertySet}\{propertyId}";
        var bytes = BitConverter.GetBytes(timestamp.UtcDateTime.ToFileTimeUtc());
        SetBinary(root, path, "", bytes, dryRun);
    }

    public static byte[] BuildUtf16DevicePath(string path) =>
        Encoding.Unicode.GetBytes(path + "\0");

    public static byte[] BuildMbrMapping(uint diskSignature, long partitionOffset = 0)
    {
        var buffer = new byte[12];
        BitConverter.TryWriteBytes(buffer.AsSpan(0, 4), diskSignature);
        BitConverter.TryWriteBytes(buffer.AsSpan(4, 8), partitionOffset);
        return buffer;
    }

    public static byte[] BuildGptMapping(Guid diskGuid)
    {
        var prefix = Encoding.ASCII.GetBytes("DMIO:ID:");
        var guidBytes = diskGuid.ToByteArray();
        var buffer = new byte[prefix.Length + guidBytes.Length];
        Buffer.BlockCopy(prefix, 0, buffer, 0, prefix.Length);
        Buffer.BlockCopy(guidBytes, 0, buffer, prefix.Length, guidBytes.Length);
        return buffer;
    }
}
