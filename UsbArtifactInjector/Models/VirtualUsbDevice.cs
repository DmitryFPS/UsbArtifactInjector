namespace UsbArtifactInjector.Models;

public enum DeviceTransportKind
{
    MassStorage,
    MtpWpd,
    UaspScsi
}

public enum InjectionDepth
{
    RegistryOnly,
    RegistryAndSetupApi,
    Full
}

public sealed class VirtualUsbDevice
{
    public required string Vid { get; init; }
    public required string Pid { get; init; }
    public required string VendorName { get; init; }
    public required string ProductName { get; init; }
    public required string SerialNumber { get; init; }
    public required DeviceTransportKind Transport { get; init; }
    public string? DriveLetter { get; init; }
    public string? VolumeSerialNumber { get; init; }
    public DateTimeOffset FirstConnectedUtc { get; init; }
    public DateTimeOffset LastConnectedUtc { get; init; }
    public DateTimeOffset? LastDisconnectedUtc { get; init; }
    public Guid ContainerId { get; init; } = Guid.NewGuid();
    public Guid VolumeGuid { get; init; } = Guid.NewGuid();
    public uint DiskSignature { get; init; } = (uint)Random.Shared.Next(1, int.MaxValue);
    public string Revision { get; init; } = "1.00";
    public string ParentIdPrefix { get; init; } = "";
    public bool IgnoreHardwareSerial { get; init; }
    public string ScsiInstanceName { get; init; } = "";
    public InjectionDepth Depth { get; init; } = InjectionDepth.Full;
    public bool WriteAllControlSets { get; init; } = false;
    public bool IncludeDeviceMigration { get; init; }
    public bool IncludeExtendedMountedDevices { get; init; }
    public bool IncludeUserProfileArtifacts { get; init; } = true;
    public bool IncludeEventLog { get; init; } = true;
    public bool IncludeSetupApiLog { get; init; } = true;
    public bool DryRun { get; init; }
    public bool CreateRegistryBackup { get; init; } = true;
    public bool ValidateAfterInject { get; init; } = true;

    public string VidPidKey => $"VID_{Vid.ToUpperInvariant()}&PID_{Pid.ToUpperInvariant()}";

    public string UsbDeviceInstanceId =>
        $@"USB\{VidPidKey}\{SerialNumber}";

    public string UsbStorFamilyName =>
        $"Disk&Ven_{SanitizeToken(VendorName)}&Prod_{SanitizeToken(ProductName)}&Rev_{Revision}";

    public string UsbStorInstanceId =>
        $@"USBSTOR\{UsbStorFamilyName}\{SerialNumber}&0";

    public string ScsiFamilyName =>
        $"Disk&Ven_{SanitizeToken(VendorName)}&Prod_{SanitizeToken(ProductName)}&Rev_{Revision}";

    public string ScsiDeviceInstanceId =>
        $@"SCSI\{ScsiFamilyName}\{EffectiveScsiInstanceName}";

    public string WpdEnumSubKey { get; init; } = "";

    public string EffectiveWpdEnumSubKey =>
        string.IsNullOrWhiteSpace(WpdEnumSubKey)
            ? $"{{{ContainerId.ToString("B").Trim('{', '}').ToUpperInvariant()}}}#0000000000000000"
            : WpdEnumSubKey;

    public string WpdDeviceInstanceId =>
        $@"SWD\WPDBUSENUM\{EffectiveWpdEnumSubKey}";

    public string EffectiveScsiInstanceName =>
        string.IsNullOrWhiteSpace(ScsiInstanceName)
            ? BuildScsiInstanceName()
            : ScsiInstanceName;

    public string EffectiveParentIdPrefix =>
        string.IsNullOrWhiteSpace(ParentIdPrefix)
            ? BuildParentIdPrefix()
            : ParentIdPrefix;

    private string BuildParentIdPrefix()
    {
        var seed = $"{Vid}:{Pid}:{SerialNumber}";
        var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(seed));
        return Convert.ToHexString(hash.AsSpan(0, 4)).ToLowerInvariant();
    }

    private string BuildScsiInstanceName()
    {
        var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes($"{Vid}{Pid}{SerialNumber}"));
        var slot = BitConverter.ToUInt32(hash, 0) & 0x7FFF;
        return $"7&{slot:X}&0&000000";
    }

    public bool ShouldInjectSetupApi =>
        Depth is InjectionDepth.RegistryAndSetupApi or InjectionDepth.Full && IncludeSetupApiLog;

    public bool ShouldInjectEventLog =>
        Depth == InjectionDepth.Full && IncludeEventLog;

    public bool ShouldInjectUserProfile =>
        Depth == InjectionDepth.Full && IncludeUserProfileArtifacts;

    private static string SanitizeToken(string value)
    {
        var chars = value.Where(char.IsLetterOrDigit).Take(20).ToArray();
        return chars.Length == 0 ? "Device" : new string(chars);
    }
}

public sealed class InjectionStepResult
{
    public required string StepName { get; init; }
    public bool Success { get; init; }
    public string Message { get; init; } = "";
    public IReadOnlyList<string> Details { get; init; } = [];
}

public sealed class InjectionResult
{
    public bool Success => Steps.All(s => s.Success);

    public bool RegistrySuccess =>
        Steps.FirstOrDefault(s => s.StepName.StartsWith("Реестр", StringComparison.Ordinal))?.Success == true;

    /// <summary>
    /// Registry (and validation when enabled) succeeded — enough for USBDeview / UsbForensicAudit registry tests.
    /// </summary>
    public bool CoreSuccess =>
        RegistrySuccess && (Validation?.Success ?? true);

    public IReadOnlyList<InjectionStepResult> FailedSteps =>
        Steps.Where(s => !s.Success).ToArray();

    public bool IsOptionalLayerFailure =>
        !Success && CoreSuccess;

    public required VirtualUsbDevice Device { get; init; }
    public required IReadOnlyList<InjectionStepResult> Steps { get; init; }
    public string? BackupRegPath { get; init; }
    public string? ManifestPath { get; init; }
    public ArtifactValidationResult? Validation { get; init; }
}

public sealed class ArtifactValidationResult
{
    public required bool Success { get; init; }
    public required int Score { get; init; }
    public required IReadOnlyList<string> Checks { get; init; }
    public required IReadOnlyList<string> Issues { get; init; }
}

public sealed class VendorProductEntry
{
    public required string Vid { get; init; }
    public required string Pid { get; init; }
    public required string VendorName { get; init; }
    public required string ProductName { get; init; }

    public string Display => $"{VendorName} — {ProductName} [{Vid}:{Pid}]";
}
