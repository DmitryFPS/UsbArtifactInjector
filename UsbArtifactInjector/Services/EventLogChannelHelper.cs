using System.Diagnostics;
using System.ServiceProcess;

namespace UsbArtifactInjector.Services;

internal static class EventLogChannelHelper
{
    public static string ResolveEvtxPath(string channel)
    {
        var fileName = channel.Replace("/", "%4", StringComparison.Ordinal) + ".evtx";
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "winevt", "Logs", fileName);
    }

    public static void EnsureChannelEnabled(string channel, List<string> details, List<string> warnings)
    {
        if (File.Exists(ResolveEvtxPath(channel)))
        {
            return;
        }

        try
        {
            RunWevtutil($"sl \"{channel}\" /e:true", TimeSpan.FromSeconds(20));
            var path = ResolveEvtxPath(channel);
            if (File.Exists(path))
            {
                details.Add($"Канал включён: {channel}");
            }
            else
            {
                warnings.Add($"Канал {channel} включён, но файл журнала не создан");
            }
        }
        catch (Exception ex)
        {
            warnings.Add($"Не удалось включить канал {channel}: {ex.Message}");
        }
    }

    public static void WithEventLogServiceStopped(Action action, List<string> details, List<string> warnings)
    {
        var stopped = false;
        try
        {
            stopped = TryStopEventLogService(details, warnings);
            action();
        }
        finally
        {
            if (stopped)
            {
                TryStartEventLogService(details, warnings);
            }
        }
    }

    public static bool WithEventLogServiceStopped(Func<bool> action, List<string> details, List<string> warnings)
    {
        var stopped = false;
        try
        {
            stopped = TryStopEventLogService(details, warnings);
            return action();
        }
        finally
        {
            if (stopped)
            {
                TryStartEventLogService(details, warnings);
            }
        }
    }

    private static bool TryStopEventLogService(List<string> details, List<string> warnings)
    {
        foreach (var dependency in new[] { "netprofm", "Wecsvc" })
        {
            TryStopService(dependency, details, warnings);
        }

        try
        {
            using var service = new ServiceController("eventlog");
            if (service.Status == ServiceControllerStatus.Stopped)
            {
                details.Add("Служба Windows Event Log уже остановлена");
                return true;
            }

            if (service.Status == ServiceControllerStatus.Running)
            {
                service.Stop();
                service.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(90));
                details.Add("Служба Windows Event Log остановлена");
                return true;
            }

            warnings.Add($"Служба Windows Event Log в состоянии {service.Status}");
        }
        catch (Exception ex)
        {
            warnings.Add($"ServiceController stop eventlog: {ex.Message}");
        }

        try
        {
            RunSc("stop eventlog", TimeSpan.FromSeconds(90));
            details.Add("Служба Windows Event Log остановлена (sc stop)");
            return true;
        }
        catch (Exception ex)
        {
            warnings.Add($"sc stop eventlog: {ex.Message}");
            return false;
        }
    }

    private static void TryStartEventLogService(List<string> details, List<string> warnings)
    {
        try
        {
            using var service = new ServiceController("eventlog");
            if (service.Status != ServiceControllerStatus.Running)
            {
                service.Start();
                service.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(90));
            }

            details.Add("Служба Windows Event Log запущена");
        }
        catch (Exception ex)
        {
            warnings.Add($"ServiceController start eventlog: {ex.Message}");
            try
            {
                RunSc("start eventlog", TimeSpan.FromSeconds(90));
                details.Add("Служба Windows Event Log запущена (sc start)");
            }
            catch (Exception ex2)
            {
                warnings.Add($"sc start eventlog: {ex2.Message}");
            }
        }

        foreach (var dependency in new[] { "netprofm", "Wecsvc" })
        {
            TryStartService(dependency, details, warnings);
        }
    }

    private static void TryStopService(string serviceName, List<string> details, List<string> warnings)
    {
        try
        {
            using var service = new ServiceController(serviceName);
            if (service.Status == ServiceControllerStatus.Running)
            {
                service.Stop();
                service.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(30));
                details.Add($"Служба {serviceName} остановлена");
            }
        }
        catch (Exception ex)
        {
            warnings.Add($"Stop {serviceName}: {ex.Message}");
        }
    }

    private static void TryStartService(string serviceName, List<string> details, List<string> warnings)
    {
        try
        {
            using var service = new ServiceController(serviceName);
            if (service.Status == ServiceControllerStatus.Stopped)
            {
                service.Start();
                service.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(30));
                details.Add($"Служба {serviceName} запущена");
            }
        }
        catch (Exception ex)
        {
            warnings.Add($"Start {serviceName}: {ex.Message}");
        }
    }

    private static void RunWevtutil(string arguments, TimeSpan timeout) =>
        RunProcess(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "wevtutil.exe"), arguments, timeout);

    private static void RunSc(string arguments, TimeSpan timeout) =>
        RunProcess(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "sc.exe"), arguments, timeout);

    private static void RunProcess(string fileName, string arguments, TimeSpan timeout)
    {
        var psi = new ProcessStartInfo
        {
            FileName = fileName,
            Arguments = arguments,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        using var process = Process.Start(psi)
            ?? throw new InvalidOperationException($"Не удалось запустить {Path.GetFileName(fileName)}");
        if (!process.WaitForExit((int)timeout.TotalMilliseconds))
        {
            process.Kill(entireProcessTree: true);
            throw new System.TimeoutException($"{Path.GetFileName(fileName)} {arguments}");
        }

        if (process.ExitCode != 0)
        {
            var err = process.StandardError.ReadToEnd();
            var output = process.StandardOutput.ReadToEnd();
            throw new InvalidOperationException(
                $"{Path.GetFileName(fileName)} ({process.ExitCode}): {err} {output}".Trim());
        }
    }
}
