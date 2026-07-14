using System.Diagnostics;
using System.Text;
using Microsoft.Win32;

namespace UsbArtifactInjector.Services;

public sealed class UsbDeviewVerificationResult
{
    public required bool Success { get; init; }
    public required IReadOnlyList<string> Issues { get; init; }
    public required IReadOnlyList<string> CheckedRows { get; init; }
    public string? ExportPath { get; init; }
}

/// <summary>
/// Exports USBDeview CSV and checks mass-storage rows for serial/hub fields.
/// </summary>
public static class UsbDeviewVerifier
{
    public static UsbDeviewVerificationResult VerifyInjectedMassStorage(
        IEnumerable<(string Vid, string Pid, string Serial, string? ExpectedDeviceName)> devices,
        string? usbDeviewPath = null)
    {
        var targets = devices
            .Select(d => (
                InstanceId: $@"USB\VID_{d.Vid.ToUpperInvariant()}&PID_{d.Pid.ToUpperInvariant()}\{d.Serial}",
                d.Serial,
                ExpectedDeviceName: d.ExpectedDeviceName ?? ReadExpectedDeviceName(d.Vid, d.Pid, d.Serial)))
            .ToArray();

        if (targets.Length == 0)
        {
            return new UsbDeviewVerificationResult
            {
                Success = true,
                Issues = [],
                CheckedRows = []
            };
        }

        var exe = ResolveUsbDeviewPath(usbDeviewPath);
        if (exe is null)
        {
            return new UsbDeviewVerificationResult
            {
                Success = false,
                Issues = ["USBDeview.exe not found (tools/USBDeview or %TEMP%/usbdeview-x64)."],
                CheckedRows = []
            };
        }

        var exportPath = Path.Combine(Path.GetTempPath(), $"usbdeview-verify-{Guid.NewGuid():N}.csv");
        try
        {
            RunExport(exe, exportPath);
            var rows = ParseCsv(File.ReadAllLines(exportPath, Encoding.Default));
            var issues = new List<string>();
            var checkedRows = new List<string>();

            foreach (var (instanceId, serial, expectedDeviceName) in targets)
            {
                var row = rows.FirstOrDefault(r =>
                    string.Equals(r.InstanceId, instanceId, StringComparison.OrdinalIgnoreCase));

                if (row is null)
                {
                    issues.Add($"Row not found for {instanceId}");
                    continue;
                }

                checkedRows.Add(
                    $"{instanceId}: name='{row.DeviceName}', serial='{row.SerialNumber}', hub='{row.HubPort}', caps='{row.Capabilities}'");

                if (string.IsNullOrWhiteSpace(row.DeviceName))
                {
                    issues.Add($"{instanceId}: empty Device Name in USBDeview");
                }
                else if (!DeviceIdentityBuilder.IsWindowsPortHubLocationInformation(row.DeviceName))
                {
                    issues.Add($"{instanceId}: Device Name should be Port_#NNNN.Hub_#0001, got '{row.DeviceName}'");
                }
                else if (!string.IsNullOrWhiteSpace(expectedDeviceName)
                         && !string.Equals(row.DeviceName, expectedDeviceName, StringComparison.OrdinalIgnoreCase))
                {
                    issues.Add($"{instanceId}: device name mismatch (expected {expectedDeviceName}, got {row.DeviceName})");
                }

                if (string.IsNullOrWhiteSpace(row.SerialNumber))
                {
                    issues.Add($"{instanceId}: empty Serial Number in USBDeview");
                }
                else if (!string.Equals(row.SerialNumber, serial, StringComparison.OrdinalIgnoreCase))
                {
                    issues.Add($"{instanceId}: serial mismatch (expected {serial}, got {row.SerialNumber})");
                }

                if (!string.IsNullOrWhiteSpace(row.HubPort))
                {
                    issues.Add($"{instanceId}: Hub/Port should be empty for mass storage, got '{row.HubPort}'");
                }

                if (!row.Capabilities.Contains("UniqueID", StringComparison.OrdinalIgnoreCase))
                {
                    issues.Add($"{instanceId}: Capabilities missing UniqueID ('{row.Capabilities}')");
                }
            }

            return new UsbDeviewVerificationResult
            {
                Success = issues.Count == 0,
                Issues = issues,
                CheckedRows = checkedRows,
                ExportPath = exportPath
            };
        }
        catch (Exception ex)
        {
            return new UsbDeviewVerificationResult
            {
                Success = false,
                Issues = [ex.Message],
                CheckedRows = [],
                ExportPath = exportPath
            };
        }
    }

    public static string FormatResult(UsbDeviewVerificationResult result)
    {
        var sb = new StringBuilder();
        sb.AppendLine(result.Success ? "USBDeview verification: OK" : "USBDeview verification: FAILED");
        foreach (var row in result.CheckedRows)
        {
            sb.AppendLine("  " + row);
        }

        foreach (var issue in result.Issues)
        {
            sb.AppendLine("  ISSUE: " + issue);
        }

        if (!string.IsNullOrWhiteSpace(result.ExportPath))
        {
            sb.AppendLine("  Export: " + result.ExportPath);
        }

        return sb.ToString();
    }

    private static void RunExport(string exe, string exportPath)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = exe,
            Arguments = $"/scomma \"{exportPath}\" /DisplayDisconnected 1 /DisplayNoPortSerial 1",
            UseShellExecute = false,
            CreateNoWindow = true
        };

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Failed to start USBDeview.exe");

        process.WaitForExit(30_000);
        if (!File.Exists(exportPath))
        {
            throw new InvalidOperationException("USBDeview export file was not created.");
        }
    }

    private static string? ResolveUsbDeviewPath(string? configuredPath)
    {
        if (!string.IsNullOrWhiteSpace(configuredPath) && File.Exists(configuredPath))
        {
            return configuredPath;
        }

        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "tools", "USBDeview", "USBDeview.exe"),
            Path.Combine(AppContext.BaseDirectory, "USBDeview.exe"),
            Path.Combine(Environment.GetEnvironmentVariable("TEMP") ?? Path.GetTempPath(), "usbdeview-x64", "USBDeview.exe")
        };

        return candidates.FirstOrDefault(File.Exists);
    }

    private static IReadOnlyList<UsbDeviewRow> ParseCsv(string[] lines)
    {
        var rows = new List<UsbDeviewRow>();
        foreach (var line in lines)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            var fields = SplitCsvLine(line);
            if (fields.Count < 30)
            {
                continue;
            }

            rows.Add(new UsbDeviewRow
            {
                DeviceName = fields[0],
                Description = fields[1],
                SerialNumber = fields.Count > 8 ? fields[8] : "",
                HubPort = fields.Count > 17 ? fields[17] : "",
                Capabilities = fields.Count > 1 ? fields[^1] : "",
                InstanceId = fields.Count > 1 ? fields[^2] : ""
            });
        }

        return rows;
    }

    private static List<string> SplitCsvLine(string line)
    {
        var fields = new List<string>();
        var current = new StringBuilder();
        var inQuotes = false;

        for (var i = 0; i < line.Length; i++)
        {
            var ch = line[i];
            if (ch == '"')
            {
                inQuotes = !inQuotes;
                continue;
            }

            if (ch == ',' && !inQuotes)
            {
                fields.Add(current.ToString());
                current.Clear();
                continue;
            }

            current.Append(ch);
        }

        fields.Add(current.ToString());
        return fields;
    }

    private static string? ReadExpectedDeviceName(string vid, string pid, string serial)
    {
        var prefix = RegistryHelper.CurrentControlSetPrefix();
        var path = $@"{prefix}\Enum\USB\VID_{vid.ToUpperInvariant()}&PID_{pid.ToUpperInvariant()}\{serial}";
        using var key = Registry.LocalMachine.OpenSubKey(path);
        var location = key?.GetValue("LocationInformation")?.ToString();
        if (!string.IsNullOrWhiteSpace(location))
        {
            return location;
        }

        return key?.GetValue("FriendlyName")?.ToString();
    }

    private sealed class UsbDeviewRow
    {
        public required string DeviceName { get; init; }
        public required string Description { get; init; }
        public required string SerialNumber { get; init; }
        public required string HubPort { get; init; }
        public required string Capabilities { get; init; }
        public required string InstanceId { get; init; }
    }
}
