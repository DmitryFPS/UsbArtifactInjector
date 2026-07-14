using System.Text;
using Microsoft.Win32;
using UsbArtifactInjector.Models;

namespace UsbArtifactInjector.Services;

public sealed class IntegrationTestReport
{
    public required bool Success { get; init; }
    public required IReadOnlyList<IntegrationScenarioResult> Scenarios { get; init; }
    public string Summary { get; init; } = "";
}

public sealed class IntegrationScenarioResult
{
    public required string Name { get; init; }
    public required bool Success { get; init; }
    public required DeviceTransportKind Transport { get; init; }
    public required string SerialNumber { get; init; }
    public required IReadOnlyList<string> Log { get; init; }
    public ArtifactValidationResult? Validation { get; init; }
}

/// <summary>
/// End-to-end test: real registry / logs / profile writes, then validation and cleanup.
/// </summary>
public sealed class IntegrationTestRunner
{
    private readonly InjectionOrchestrator _orchestrator = new();
    private readonly ArtifactValidator _validator = new();

    public IntegrationTestReport RunAll()
    {
        var scenarios = new List<IntegrationScenarioResult>
        {
            RunScenario("MassStorage-Full", DeviceTransportKind.MassStorage, driveLetter: "T"),
            RunScenario("UaspScsi-Full", DeviceTransportKind.UaspScsi, driveLetter: "U"),
            RunScenario("MtpWpd-Full", DeviceTransportKind.MtpWpd, driveLetter: null)
        };

        var success = scenarios.All(s => s.Success);
        var sb = new StringBuilder();
        sb.AppendLine(success ? "INTEGRATION TEST: PASS" : "INTEGRATION TEST: FAIL");
        foreach (var scenario in scenarios)
        {
            sb.AppendLine($"  [{ (scenario.Success ? "OK" : "FAIL") }] {scenario.Name} serial={scenario.SerialNumber}");
            if (scenario.Validation is not null)
            {
                sb.AppendLine($"       validation score={scenario.Validation.Score}% issues={scenario.Validation.Issues.Count}");
            }
        }

        return new IntegrationTestReport
        {
            Success = success,
            Scenarios = scenarios,
            Summary = sb.ToString()
        };
    }

    private IntegrationScenarioResult RunScenario(
        string name,
        DeviceTransportKind transport,
        string? driveLetter)
    {
        var log = new List<string>();
        var serial = $"TST_{Guid.NewGuid():N}"[..16].ToUpperInvariant();
        VirtualUsbDevice? device = null;

        try
        {
            device = BuildTestDevice(transport, serial, driveLetter);
            log.Add($"Inject {transport} VID=0781 PID=5581 serial={serial}");

            var result = _orchestrator.Execute(device);
            foreach (var step in result.Steps)
            {
                log.Add($"  [{step.StepName}] {(step.Success ? "OK" : "FAIL")}: {step.Message}");
                if (!step.Success)
                {
                    log.AddRange(step.Details.Take(5).Select(d => "    " + d));
                }
            }

            if (!result.Success)
            {
                log.Add("WARNING: orchestrator reported step failures (see above)");
            }

            log.Add("Post-checks:");
            var postChecks = RunPostChecks(device, result).ToList();
            log.AddRange(postChecks);

            var validation = result.Validation ?? _validator.Validate(device);
            log.Add($"Validator: score={validation.Score}% success={validation.Success}");
            foreach (var issue in validation.Issues)
            {
                log.Add("  ! " + issue);
            }

            var success = result.RegistrySuccess && validation.Success;
            foreach (var line in postChecks)
            {
                if (line.Contains("(FAIL)", StringComparison.Ordinal)
                    || line.Contains("NOT FOUND", StringComparison.Ordinal))
                {
                    success = false;
                }
            }

            if (success && transport == DeviceTransportKind.MassStorage)
            {
                var usbDeview = UsbDeviewVerifier.VerifyInjectedMassStorage([
                    (device.Vid, device.Pid, device.SerialNumber, DeviceIdentityBuilder.BuildLocationInformation(device))
                ]);
                log.Add(UsbDeviewVerifier.FormatResult(usbDeview).TrimEnd());
                if (!usbDeview.Success)
                {
                    success = false;
                }
            }

            return new IntegrationScenarioResult
            {
                Name = name,
                Success = success,
                Transport = transport,
                SerialNumber = serial,
                Log = log,
                Validation = validation
            };
        }
        catch (Exception ex)
        {
            log.Add("EXCEPTION: " + ex);
            return Fail(name, transport, serial, log, null);
        }
        finally
        {
            if (device is not null)
            {
                try
                {
                    var removed = RegistryArtifactCleaner.RemoveDeviceArtifacts(device);
                    log.Add($"Cleanup: removed {removed} registry artifacts for {device.SerialNumber}");
                }
                catch (Exception ex)
                {
                    log.Add("Cleanup warning: " + ex.Message);
                }
            }
        }
    }

    private static VirtualUsbDevice BuildTestDevice(
        DeviceTransportKind transport,
        string serial,
        string? driveLetter) =>
        new()
        {
            Vid = "0781",
            Pid = "5581",
            VendorName = "SanDisk",
            ProductName = "Integration Test Device",
            SerialNumber = serial,
            Transport = transport,
            DriveLetter = driveLetter,
            VolumeSerialNumber = "DEADBEEF",
            FirstConnectedUtc = DateTimeOffset.UtcNow.AddDays(-14),
            LastConnectedUtc = DateTimeOffset.UtcNow.AddHours(-2),
            LastDisconnectedUtc = DateTimeOffset.UtcNow.AddHours(-1),
            Depth = InjectionDepth.Full,
            WriteAllControlSets = false,
            IncludeSetupApiLog = true,
            IncludeEventLog = true,
            IncludeUserProfileArtifacts = transport != DeviceTransportKind.MtpWpd || driveLetter is not null,
            ValidateAfterInject = true,
            CreateRegistryBackup = false,
            DryRun = false
        };

    private static IEnumerable<string> RunPostChecks(VirtualUsbDevice device, InjectionResult result)
    {
        var prefix = RegistryHelper.CurrentControlSetPrefix();
        var usbPath = $@"{prefix}\Enum\USB\{device.VidPidKey}\{device.SerialNumber}";

        yield return CheckRegistryKey(usbPath, "USB Enum");
        yield return CheckRegistryValue(usbPath, "ClassGUID", WindowsPnPGuids.UsbSetupClass);
        yield return CheckRegistryValue(usbPath, "ContainerID", device.ContainerId.ToString("B").ToUpperInvariant());

        if (device.Transport != DeviceTransportKind.MtpWpd)
        {
            var storPath = $@"{prefix}\Enum\USBSTOR\{device.UsbStorFamilyName}\{device.SerialNumber}&0";
            yield return CheckRegistryKey(storPath, "USBSTOR Enum");
        }

        if (device.Transport == DeviceTransportKind.MtpWpd)
        {
            var wpdPath = $@"{prefix}\Enum\SWD\WPDBUSENUM\{device.EffectiveWpdEnumSubKey}";
            yield return CheckRegistryKey(wpdPath, "WPD Enum");
            yield return CheckRegistryKey(
                $@"SOFTWARE\Microsoft\Windows Portable Devices\Devices\{DeviceIdentityBuilder.BuildPortableDevicesKey(device)}",
                "Portable Devices",
                Registry.LocalMachine);
        }

        if (device.ShouldInjectSetupApi)
        {
            var setupStep = result.Steps.FirstOrDefault(s => s.StepName.Contains("SetupAPI", StringComparison.Ordinal));
            var inStepDetails = setupStep?.Details.Any(d =>
                d.Contains(device.SerialNumber, StringComparison.OrdinalIgnoreCase)
                && d.Contains(device.VidPidKey, StringComparison.OrdinalIgnoreCase)) == true;

            if (setupStep?.Success == true && inStepDetails)
            {
                yield return "SetupAPI step contains test device sections: OK";
            }
            else
            {
                var logPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "INF", "setupapi.dev.log");
                var inFile = false;
                if (File.Exists(logPath))
                {
                    var tail = ReadSetupApiTail(logPath, 512 * 1024);
                    inFile = tail.Contains(device.SerialNumber, StringComparison.OrdinalIgnoreCase)
                             && tail.Contains(device.VidPidKey, StringComparison.OrdinalIgnoreCase);
                }

                yield return inFile
                    ? "SetupAPI dev.log tail contains test device: OK"
                    : "SetupAPI step/file missing test device: FAIL";
            }
        }
    }

    private static string CheckRegistryKey(string path, string label, RegistryKey? root = null)
    {
        root ??= Registry.LocalMachine;
        using var key = root.OpenSubKey(path);
        return key is not null ? $"{label}: OK ({path})" : $"{label}: NOT FOUND ({path})";
    }

    private static string CheckRegistryValue(string path, string valueName, string expected, RegistryKey? root = null)
    {
        root ??= Registry.LocalMachine;
        using var key = root.OpenSubKey(path);
        var actual = key?.GetValue(valueName)?.ToString();
        return string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase)
            ? $"{valueName}={expected}: OK"
            : $"{valueName}: expected {expected}, got {actual ?? "<null>"} (FAIL)";
    }

    private static string ReadSetupApiTail(string path, int maxBytes)
    {
        using var stream = File.OpenRead(path);
        var length = stream.Length;
        var offset = Math.Max(0, length - maxBytes);
        if (offset % 2 != 0)
        {
            offset++;
        }

        stream.Seek(offset, SeekOrigin.Begin);
        var buffer = new byte[length - offset];
        _ = stream.Read(buffer, 0, buffer.Length);
        return Encoding.Unicode.GetString(buffer);
    }

    private static IntegrationScenarioResult Fail(
        string name,
        DeviceTransportKind transport,
        string serial,
        List<string> log,
        ArtifactValidationResult? validation) =>
        new()
        {
            Name = name,
            Success = false,
            Transport = transport,
            SerialNumber = serial,
            Log = log,
            Validation = validation
        };
}
