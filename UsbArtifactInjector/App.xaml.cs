using System.IO;
using System.Windows;
using UsbArtifactInjector.Services;

namespace UsbArtifactInjector;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        EncodingProviderHelper.EnsureRegistered();

        if (e.Args.Contains("--integration-test", StringComparer.OrdinalIgnoreCase))
        {
            RunIntegrationTestAndExit();
            return;
        }

        if (e.Args.Contains("--cleanup-stale", StringComparer.OrdinalIgnoreCase))
        {
            var removeMigration = e.Args.Contains("--include-migration", StringComparer.OrdinalIgnoreCase);
            var removeMounted = e.Args.Contains("--include-mounted-devices", StringComparer.OrdinalIgnoreCase);
            RunStaleCleanupAndExit(removeMigration, removeMounted);
            return;
        }

        if (e.Args.Contains("--verify-usbdeview", StringComparer.OrdinalIgnoreCase))
        {
            RunUsbDeviewVerifyAndExit(e.Args);
            return;
        }

        DispatcherUnhandledException += (_, args) =>
        {
            MessageBox.Show(
                args.Exception.ToString(),
                "UsbArtifactInjector — ошибка",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            args.Handled = true;
        };

        if (!AdminHelper.IsRunningAsAdmin())
        {
            MessageBox.Show(
                "Приложение можно открыть только с правами администратора.\n\n" +
                "Закройте это сообщение и запустите UsbArtifactInjector.exe «От имени администратора».",
                "Требуются права администратора",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            Shutdown(-1);
            return;
        }

        var mainWindow = new MainWindow();
        MainWindow = mainWindow;
        mainWindow.Show();
    }

    private static void RunIntegrationTestAndExit()
    {
        if (!AdminHelper.IsRunningAsAdmin())
        {
            Console.Error.WriteLine("FAIL: integration test requires administrator privileges.");
            Environment.Exit(2);
        }

        var reportPath = Path.Combine(AppContext.BaseDirectory, "integration-test-report.txt");
        var report = new IntegrationTestRunner().RunAll();

        File.WriteAllText(reportPath, report.Summary + Environment.NewLine + Environment.NewLine +
            string.Join(Environment.NewLine + Environment.NewLine,
                report.Scenarios.Select(s => $"=== {s.Name} ===" + Environment.NewLine + string.Join(Environment.NewLine, s.Log))));

        Console.WriteLine(report.Summary);
        Console.WriteLine($"Report: {reportPath}");
        Environment.Exit(report.Success ? 0 : 1);
    }

    private static void RunStaleCleanupAndExit(bool removeInjectorMigrationEntries, bool removeInjectorMountedDevices)
    {
        if (!AdminHelper.IsRunningAsAdmin())
        {
            Console.Error.WriteLine("FAIL: cleanup requires administrator privileges.");
            Environment.Exit(2);
        }

        var report = StaleArtifactCleaner.Run(removeInjectorMigrationEntries, removeInjectorMountedDevices);
        var text = StaleArtifactCleaner.FormatReport(report);
        var reportPath = Path.Combine(AppContext.BaseDirectory, "cleanup-stale-report.txt");
        File.WriteAllText(reportPath, text);
        Console.WriteLine(text);
        Console.WriteLine($"Report: {reportPath}");
        Environment.Exit(0);
    }

    private static void RunUsbDeviewVerifyAndExit(string[] args)
    {
        if (!AdminHelper.IsRunningAsAdmin())
        {
            Console.Error.WriteLine("FAIL: USBDeview verify requires administrator privileges.");
            Environment.Exit(2);
        }

        StaleArtifactCleaner.Run();

        var devices = new List<(string Vid, string Pid, string Serial, string? ExpectedDeviceName)>();
        foreach (var arg in args)
        {
            if (!arg.StartsWith("--device=", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var parts = arg["--device=".Length..].Split(':', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 3)
            {
                devices.Add((parts[0], parts[1], parts[2], null));
            }
            else if (parts.Length >= 4)
            {
                devices.Add((parts[0], parts[1], parts[2], parts[3]));
            }
        }

        if (devices.Count == 0)
        {
            devices.AddRange(DiscoverMassStorageUsbDevices());
        }

        var result = UsbDeviewVerifier.VerifyInjectedMassStorage(devices);
        var text = UsbDeviewVerifier.FormatResult(result);
        var reportPath = Path.Combine(AppContext.BaseDirectory, "usbdeview-verify-report.txt");
        File.WriteAllText(reportPath, text);
        Console.WriteLine(text);
        Console.WriteLine($"Report: {reportPath}");
        Environment.Exit(result.Success ? 0 : 1);
    }

    private static IEnumerable<(string Vid, string Pid, string Serial, string? ExpectedDeviceName)> DiscoverMassStorageUsbDevices()
    {
        var prefix = RegistryHelper.CurrentControlSetPrefix();
        using var root = Microsoft.Win32.Registry.LocalMachine.OpenSubKey($@"{prefix}\Enum\USB");
        if (root is null)
        {
            yield break;
        }

        foreach (var family in root.GetSubKeyNames())
        {
            if (!family.StartsWith("VID_", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var vidPart = family.Split('&', 2)[0];
            var pidPart = family.Contains('&') ? family.Split('&', 2)[1] : "";
            if (!vidPart.StartsWith("VID_", StringComparison.OrdinalIgnoreCase)
                || !pidPart.StartsWith("PID_", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var vid = vidPart["VID_".Length..];
            var pid = pidPart["PID_".Length..];

            using var familyKey = root.OpenSubKey(family);
            if (familyKey is null)
            {
                continue;
            }

            foreach (var instance in familyKey.GetSubKeyNames())
            {
                using var instanceKey = familyKey.OpenSubKey(instance);
                var service = instanceKey?.GetValue("Service")?.ToString();
                if (!DeviceIdentityBuilder.IsUsbDeviewMassStorageService(service)
                    || !DeviceIdentityBuilder.LooksLikeHardwareSerial(instance))
                {
                    continue;
                }

                yield return (vid, pid, instance, instanceKey?.GetValue("FriendlyName")?.ToString());
            }
        }
    }
}

internal static class EncodingProviderHelper
{
    public static void EnsureRegistered() =>
        System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
}

internal static class AdminHelper
{
    public static bool IsRunningAsAdmin()
    {
        using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
        var principal = new System.Security.Principal.WindowsPrincipal(identity);
        return principal.IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
    }
}
