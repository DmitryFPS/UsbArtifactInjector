using System.Diagnostics;
using System.Text;
using UsbArtifactInjector.Models;

namespace UsbArtifactInjector.Services;

public sealed class BackupService
{
    public (string? RegPath, string? ManifestPath) CreateBackup(VirtualUsbDevice device, IReadOnlyList<string> registryPaths)
    {
        if (device.DryRun || !device.CreateRegistryBackup)
        {
            return (null, null);
        }

        var stamp = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss");
        var baseDir = AppContext.BaseDirectory;
        var regPath = Path.Combine(baseDir, $"UsbArtifactInjector_backup_{stamp}.reg");
        var manifestPath = Path.Combine(baseDir, $"UsbArtifactInjector_manifest_{stamp}.txt");

        ExportRegistry(regPath);
        File.WriteAllLines(manifestPath, registryPaths, Encoding.UTF8);

        return (regPath, manifestPath);
    }

    private static void ExportRegistry(string regPath)
    {
        var psi = new ProcessStartInfo
        {
            FileName = "reg.exe",
            Arguments = $"""export "HKLM\SYSTEM" "{regPath}" /y""",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        using var process = Process.Start(psi)
            ?? throw new InvalidOperationException("Не удалось запустить reg.exe");
        process.WaitForExit(120_000);

        if (process.ExitCode != 0)
        {
            var err = process.StandardError.ReadToEnd();
            throw new InvalidOperationException($"reg export завершился с кодом {process.ExitCode}: {err}");
        }
    }
}

public sealed class InjectionOrchestrator
{
    private readonly RegistryInjector _registry = new();
    private readonly SetupApiLogInjector _setupApi = new();
    private readonly EventLogInjector _eventLog = new();
    private readonly UserProfileInjector _userProfile = new();
    private readonly BackupService _backup = new();
    private readonly ArtifactValidator _validator = new();

    public InjectionResult Execute(VirtualUsbDevice device)
    {
        var steps = new List<InjectionStepResult>();

        var registryResult = _registry.Inject(device);
        steps.Add(registryResult);

        if (device.ShouldInjectSetupApi)
        {
            steps.Add(_setupApi.Inject(device));
        }

        if (device.ShouldInjectEventLog)
        {
            steps.Add(_eventLog.Inject(device));
        }

        if (device.ShouldInjectUserProfile)
        {
            steps.Add(_userProfile.Inject(device));
        }

        string? backupPath = null;
        string? manifestPath = null;
        if (!device.DryRun && device.CreateRegistryBackup && registryResult.Success)
        {
            (backupPath, manifestPath) = _backup.CreateBackup(device, registryResult.Details);
        }

        ArtifactValidationResult? validation = null;
        if (!device.DryRun && device.ValidateAfterInject && registryResult.Success)
        {
            validation = _validator.Validate(device);
            steps.Add(new InjectionStepResult
            {
                StepName = "Валидация (round-trip)",
                Success = validation.Success,
                Message = validation.Success
                    ? $"Проверок пройдено: {validation.Checks.Count}, score {validation.Score}%"
                    : $"Score {validation.Score}%: {string.Join("; ", validation.Issues)}",
                Details = validation.Issues.Count > 0
                    ? validation.Issues
                    : validation.Checks
            });
        }

        return new InjectionResult
        {
            Device = device,
            Steps = steps,
            BackupRegPath = backupPath,
            ManifestPath = manifestPath,
            Validation = validation
        };
    }
}
