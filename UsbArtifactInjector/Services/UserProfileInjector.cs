using Microsoft.Win32;
using UsbArtifactInjector.Models;

namespace UsbArtifactInjector.Services;

public sealed class UserProfileInjector
{
    public InjectionStepResult Inject(VirtualUsbDevice device)
    {
        var details = new List<string>();
        try
        {
            if (!device.ShouldInjectUserProfile)
            {
                return new InjectionStepResult
                {
                    StepName = "Профиль пользователя",
                    Success = true,
                    Message = "Пропущено по профилю глубины",
                    Details = details
                };
            }

            WriteMountPoints2(device, details);
            WriteTypedPaths(device, details);
            WriteAutoplayKnownDevice(device, details);
            WritePortableDevicesProfile(device, details);
            WriteRecentLnk(device, details);
            WriteJumpListLnk(device, details);

            return new InjectionStepResult
            {
                StepName = "Профиль пользователя (MountPoints2/TypedPaths/LNK)",
                Success = true,
                Message = $"Записано элементов: {details.Count}",
                Details = details
            };
        }
        catch (Exception ex)
        {
            return new InjectionStepResult
            {
                StepName = "Профиль пользователя (MountPoints2/TypedPaths/LNK)",
                Success = false,
                Message = ex.Message,
                Details = details
            };
        }
    }

    private static void WriteMountPoints2(VirtualUsbDevice device, List<string> details)
    {
        if (string.IsNullOrWhiteSpace(device.DriveLetter))
        {
            return;
        }

        var sid = WindowsIdentityHelper.CurrentUserSid();
        var letter = char.ToUpperInvariant(device.DriveLetter.Trim().TrimEnd(':')[0]);
        var volumeKey = $@"Software\Microsoft\Windows\CurrentVersion\Explorer\MountPoints2\{letter}:";
        var guidKey = $@"Software\Microsoft\Windows\CurrentVersion\Explorer\MountPoints2\{{{device.VolumeGuid:D}}}";
        var cpcKey = $@"Software\Microsoft\Windows\CurrentVersion\Explorer\MountPoints2\CPC\Volume\{{{device.VolumeGuid:D}}}";

        using var users = Registry.Users;
        using var profile = users.OpenSubKey(sid, true)
            ?? throw new InvalidOperationException($"Профиль пользователя недоступен: {sid}");

        if (!device.DryRun)
        {
            foreach (var path in new[] { volumeKey, guidKey, cpcKey })
            {
                using var key = profile.CreateSubKey(path, true);
                key.SetValue("_LabelFromReg", device.ProductName, RegistryValueKind.String);
                key.SetValue("_LabelFromDesktopINI", device.ProductName, RegistryValueKind.String);
            }
        }

        details.Add($@"HKU\{sid}\{volumeKey}");
        details.Add($@"HKU\{sid}\{guidKey}");
        details.Add($@"HKU\{sid}\{cpcKey}");
    }

    private static void WriteTypedPaths(VirtualUsbDevice device, List<string> details)
    {
        if (string.IsNullOrWhiteSpace(device.DriveLetter))
        {
            return;
        }

        var sid = WindowsIdentityHelper.CurrentUserSid();
        var letter = char.ToUpperInvariant(device.DriveLetter.Trim().TrimEnd(':')[0]);
        var target = $@"{letter}:\";
        var typedPathsRoot = @"Software\Microsoft\Windows\CurrentVersion\Explorer\TypedPaths";

        using var users = Registry.Users;
        using var profile = users.OpenSubKey(sid, true)
            ?? throw new InvalidOperationException($"Профиль пользователя недоступен: {sid}");

        if (!device.DryRun)
        {
            using var key = profile.CreateSubKey(typedPathsRoot, true);
            key.SetValue("url1", target, RegistryValueKind.String);
        }

        details.Add($@"HKU\{sid}\{typedPathsRoot}\url1={target}");
    }

    private static void WriteAutoplayKnownDevice(VirtualUsbDevice device, List<string> details)
    {
        var sid = WindowsIdentityHelper.CurrentUserSid();
        var deviceKey = $@"VID_{device.Vid}&PID_{device.Pid}+{device.SerialNumber}";
        var path = $@"Software\Microsoft\Windows\CurrentVersion\Explorer\AutoplayHandlers\KnownDevices\{deviceKey}";

        using var users = Registry.Users;
        using var profile = users.OpenSubKey(sid, true)
            ?? throw new InvalidOperationException($"Профиль пользователя недоступен: {sid}");

        if (!device.DryRun)
        {
            using var key = profile.CreateSubKey(path, true);
            key.SetValue("DeviceDescription", device.ProductName, RegistryValueKind.String);
            key.SetValue("DeviceManufacturer", device.VendorName, RegistryValueKind.String);
        }

        details.Add($@"HKU\{sid}\{path}");
    }

    private static void WritePortableDevicesProfile(VirtualUsbDevice device, List<string> details)
    {
        if (device.Transport != DeviceTransportKind.MtpWpd)
        {
            return;
        }

        var sid = WindowsIdentityHelper.CurrentUserSid();
        var path = $@"Software\Microsoft\Windows\CurrentVersion\Explorer\Portable Devices\Devices\{device.ProductName}";

        using var users = Registry.Users;
        using var profile = users.OpenSubKey(sid, true)
            ?? throw new InvalidOperationException($"Профиль пользователя недоступен: {sid}");

        if (!device.DryRun)
        {
            using var key = profile.CreateSubKey(path, true);
            key.SetValue("FriendlyName", device.ProductName, RegistryValueKind.String);
            key.SetValue("Manufacturer", device.VendorName, RegistryValueKind.String);
            key.SetValue("Description", device.ProductName, RegistryValueKind.String);
        }

        details.Add($@"HKU\{sid}\{path}");
    }

    private static void WriteRecentLnk(VirtualUsbDevice device, List<string> details)
    {
        if (string.IsNullOrWhiteSpace(device.DriveLetter))
        {
            return;
        }

        var letter = char.ToUpperInvariant(device.DriveLetter.Trim().TrimEnd(':')[0]);
        var recentDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            @"Microsoft\Windows\Recent");

        var targetPath = $@"{letter}:\";
        var lnkPath = Path.Combine(recentDir, $"USB_{device.SerialNumber}.lnk");

        if (device.DryRun)
        {
            details.Add(lnkPath);
            return;
        }

        Directory.CreateDirectory(recentDir);
        var lnkBytes = LnkBuilder.CreateShortcut(targetPath, device.VolumeSerialNumber ?? "00000000");
        File.WriteAllBytes(lnkPath, lnkBytes);
        File.SetCreationTimeUtc(lnkPath, device.LastConnectedUtc.UtcDateTime);
        File.SetLastWriteTimeUtc(lnkPath, device.LastConnectedUtc.UtcDateTime);
        File.SetLastAccessTimeUtc(lnkPath, device.LastConnectedUtc.UtcDateTime);
        details.Add(lnkPath);
    }

    private static void WriteJumpListLnk(VirtualUsbDevice device, List<string> details)
    {
        if (string.IsNullOrWhiteSpace(device.DriveLetter))
        {
            return;
        }

        var letter = char.ToUpperInvariant(device.DriveLetter.Trim().TrimEnd(':')[0]);
        var jumpDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            @"Microsoft\Windows\Recent\AutomaticDestinations");

        var targetPath = $@"{letter}:\README.txt";
        var lnkPath = Path.Combine(jumpDir, $"USB_{device.Vid}_{device.Pid}_{device.SerialNumber}.customDestinations-ms");

        if (device.DryRun)
        {
            details.Add(lnkPath);
            return;
        }

        Directory.CreateDirectory(jumpDir);
        var lnkBytes = LnkBuilder.CreateShortcut(targetPath, device.VolumeSerialNumber ?? "00000000");
        File.WriteAllBytes(lnkPath, lnkBytes);
        File.SetCreationTimeUtc(lnkPath, device.LastConnectedUtc.UtcDateTime);
        File.SetLastWriteTimeUtc(lnkPath, device.LastConnectedUtc.UtcDateTime);
        details.Add(lnkPath);
    }
}

internal static class WindowsIdentityHelper
{
    public static string CurrentUserSid()
    {
        var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
        return identity.User?.Value ?? throw new InvalidOperationException("Не удалось определить SID пользователя");
    }
}

internal static class LnkBuilder
{
    public static byte[] CreateShortcut(string targetPath, string volumeSerialNumberHex)
    {
        using var ms = new MemoryStream();
        using var writer = new BinaryWriter(ms);

        writer.Write(new byte[] { 0x4C, 0x00, 0x00, 0x00 });
        writer.Write(new Guid("00021401-0000-0000-C000-000000000046").ToByteArray());
        writer.Write((uint)0x00000001);
        writer.Write(new byte[16]);
        writer.Write((uint)0x00000000);
        writer.Write((uint)0x00000000);

        var flags = 0x00000001 | 0x00000080 | 0x00000100;
        writer.Write((uint)flags);
        writer.Write((uint)0);
        writer.Write(new byte[8]);
        writer.Write(new byte[8]);
        writer.Write((uint)0);
        writer.Write((uint)0);

        WriteStringData(writer, targetPath);
        WriteStringData(writer, "");
        WriteStringData(writer, "");
        WriteStringData(writer, "");

        var vsn = uint.TryParse(volumeSerialNumberHex, System.Globalization.NumberStyles.HexNumber, null, out var parsed)
            ? parsed
            : 0u;
        writer.Write((uint)0x00000003);
        writer.Write(vsn);
        writer.Write((uint)0);
        writer.Write((ulong)0);

        return ms.ToArray();
    }

    private static void WriteStringData(BinaryWriter writer, string value)
    {
        var bytes = System.Text.Encoding.Unicode.GetBytes(value + '\0');
        writer.Write((ushort)bytes.Length);
        writer.Write(bytes);
    }
}
