using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using UsbArtifactInjector.Models;
using UsbArtifactInjector.Services;

namespace UsbArtifactInjector;

public partial class MainWindow : Window
{
    private readonly InjectionOrchestrator _orchestrator = new();
    private readonly ObservableCollection<VendorProductEntry> _searchResults = [];

    public MainWindow()
    {
        InitializeComponent();
        DeviceGrid.ItemsSource = _searchResults;

        TransportCombo.SelectedIndex = 0;
        DepthCombo.SelectedIndex = 0;
        FirstConnectDateBox.Text = DateTime.Today.AddDays(-7).ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
        LastConnectDateBox.Text = DateTime.Today.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
        FirstConnectTime.Text = "10:00:00";
        LastConnectTime.Text = "14:30:00";
        DriveLetterBox.Text = "";
        SerialBox.Text = GenerateSerial();

        VendorCountText.Text = UsbVendorDatabase.Instance.Vendors.Count.ToString();
        TrySetBranding();
        AppendLog("Готов. Эмуляция следов для реального тестирования forensic-инструментов.");
    }

    private void TrySetBranding()
    {
        try
        {
            var logo = AppBranding.LoadLogo(256);
            if (logo is not null)
            {
                HeaderLogoImage.Source = logo;
            }

            var icon = AppBranding.LoadLogo(48);
            if (icon is not null)
            {
                Icon = icon;
            }
        }
        catch
        {
            // иконка необязательна
        }
    }

    private void SearchButton_Click(object sender, RoutedEventArgs e) => RunSearch();

    private void SearchField_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            RunSearch();
        }
    }

    private void RunSearch()
    {
        _searchResults.Clear();
        foreach (var item in UsbVendorDatabase.Instance.Search(
                     SearchVidBox.Text,
                     SearchPidBox.Text,
                     SearchNameBox.Text,
                     300))
        {
            _searchResults.Add(new VendorProductEntry
            {
                Vid = item.Vid,
                Pid = item.Pid,
                VendorName = item.Vendor,
                ProductName = item.Product
            });
        }

        var summary = string.Join(", ", new[]
        {
            string.IsNullOrWhiteSpace(SearchVidBox.Text) ? null : $"VID={SearchVidBox.Text.Trim()}",
            string.IsNullOrWhiteSpace(SearchPidBox.Text) ? null : $"PID={SearchPidBox.Text.Trim()}",
            string.IsNullOrWhiteSpace(SearchNameBox.Text) ? null : $"«{SearchNameBox.Text.Trim()}»"
        }.Where(x => x is not null));

        AppendLog($"Поиск ({summary}): {_searchResults.Count} результатов.");
        StatusText.Text = _searchResults.Count == 0
            ? "Ничего не найдено — измените VID/PID или название"
            : $"Найдено устройств: {_searchResults.Count}";
    }

    private void DeviceGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (DeviceGrid.SelectedItem is not VendorProductEntry entry)
        {
            return;
        }

        VidBox.Text = entry.Vid;
        PidBox.Text = entry.Pid;
        VendorBox.Text = entry.VendorName;
        ProductBox.Text = entry.ProductName;
        StatusText.Text = entry.Display + " → вкладка «Параметры эмуляции»";
    }

    private void RandomSerialButton_Click(object sender, RoutedEventArgs e) =>
        SerialBox.Text = GenerateSerial();

    private void RandomVsnButton_Click(object sender, RoutedEventArgs e) =>
        VsnBox.Text = GenerateVsn();

    private async void InjectButton_Click(object sender, RoutedEventArgs e) =>
        await RunEmulationAsync(dryRun: false);

    private async void DryRunButton_Click(object sender, RoutedEventArgs e) =>
        await RunEmulationAsync(dryRun: true);

    private async Task RunEmulationAsync(bool dryRun)
    {
        try
        {
            InjectButton.IsEnabled = false;
            DryRunButton.IsEnabled = false;
            var device = BuildDevice(dryRun);
            var verb = dryRun ? "Симуляция" : "Эмуляция";
            AppendLog($"{verb}: {device.VendorName} {device.ProductName} [{device.Vid}:{device.Pid}] serial={device.SerialNumber}");
            AppendLog(string.IsNullOrWhiteSpace(device.DriveLetter)
                ? "Буква диска: не задана — MountedDevices и MountPoints2 не записываются."
                : $"Буква диска: {char.ToUpperInvariant(device.DriveLetter.Trim().TrimEnd(':')[0])}: — будут записи MountedDevices/MountPoints2.");
            StatusText.Text = dryRun ? "Симуляция…" : "Применение эмуляции…";

            var result = await Task.Run(() => _orchestrator.Execute(device));
            foreach (var step in result.Steps)
            {
                AppendLog($"[{step.StepName}] {(step.Success ? "OK" : "FAIL")}: {step.Message}");
                foreach (var detail in step.Details.Take(8))
                {
                    AppendLog("  • " + detail);
                }
            }

            if (result.BackupRegPath is not null)
            {
                AppendLog("Резервная копия: " + result.BackupRegPath);
            }

            if (!dryRun)
            {
                var (message, icon) = BuildCompletionDialog(result);
                MessageBox.Show(message, "UsbArtifactInjector", MessageBoxButton.OK, icon);
            }

            StatusText.Text = result.Success
                ? (dryRun ? "Симуляция завершена" : "Эмуляция применена")
                : result.CoreSuccess
                    ? "Применено (есть предупреждения)"
                    : "Завершено с ошибками";
        }
        catch (Exception ex)
        {
            AppendLog("ОШИБКА: " + ex.Message);
            StatusText.Text = "Ошибка";
            if (!dryRun)
            {
                MessageBox.Show(ex.Message, "Ошибка", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
        finally
        {
            InjectButton.IsEnabled = true;
            DryRunButton.IsEnabled = true;
        }
    }

    private VirtualUsbDevice BuildDevice(bool dryRun)
    {
        var vid = NormalizeHex(VidBox.Text, 4);
        var pid = NormalizeHex(PidBox.Text, 4);
        var vendor = string.IsNullOrWhiteSpace(VendorBox.Text)
            ? UsbVendorDatabase.Instance.LookupVendor(vid) ?? "Unknown"
            : VendorBox.Text.Trim();
        var product = string.IsNullOrWhiteSpace(ProductBox.Text)
            ? UsbVendorDatabase.Instance.LookupProduct(vid, pid) ?? "USB Device"
            : ProductBox.Text.Trim();

        var first = CombineDateTime(FirstConnectDateBox.Text, FirstConnectTime.Text);
        var last = CombineDateTime(LastConnectDateBox.Text, LastConnectTime.Text);
        if (last < first)
        {
            throw new InvalidOperationException("Дата последнего подключения не может быть раньше первого.");
        }

        var transport = TransportCombo.SelectedIndex switch
        {
            1 => DeviceTransportKind.UaspScsi,
            2 => DeviceTransportKind.MtpWpd,
            _ => DeviceTransportKind.MassStorage
        };

        var depth = DepthCombo.SelectedIndex switch
        {
            1 => InjectionDepth.RegistryAndSetupApi,
            2 => InjectionDepth.RegistryOnly,
            _ => InjectionDepth.Full
        };

        return new VirtualUsbDevice
        {
            Vid = vid,
            Pid = pid,
            VendorName = vendor,
            ProductName = product,
            SerialNumber = string.IsNullOrWhiteSpace(SerialBox.Text) ? GenerateSerial() : SerialBox.Text.Trim(),
            Transport = transport,
            DriveLetter = string.IsNullOrWhiteSpace(DriveLetterBox.Text) ? null : DriveLetterBox.Text.Trim(),
            VolumeSerialNumber = string.IsNullOrWhiteSpace(VsnBox.Text)
                ? GenerateVsn()
                : VsnBox.Text.Trim().ToUpperInvariant(),
            FirstConnectedUtc = first,
            LastConnectedUtc = last,
            LastDisconnectedUtc = last.AddMinutes(30),
            Depth = depth,
            WriteAllControlSets = AllControlSetsCheck.IsChecked == true,
            IncludeDeviceMigration = DeviceMigrationCheck.IsChecked == true,
            IncludeExtendedMountedDevices = ExtendedMountedDevicesCheck.IsChecked == true,
            IncludeSetupApiLog = SetupApiCheck.IsChecked == true,
            IncludeEventLog = EventLogCheck.IsChecked == true,
            IncludeUserProfileArtifacts = UserProfileCheck.IsChecked == true,
            ValidateAfterInject = ValidateCheck.IsChecked == true,
            DryRun = dryRun,
            CreateRegistryBackup = BackupCheck.IsChecked == true && !dryRun
        };
    }

    private static DateTimeOffset CombineDateTime(string dateText, string timeText)
    {
        dateText = dateText.Trim();
        if (!DateTime.TryParseExact(
                dateText,
                ["dd.MM.yyyy", "d.M.yyyy", "dd/MM/yyyy", "yyyy-MM-dd"],
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var date)
            && !DateTime.TryParse(dateText, CultureInfo.CurrentCulture, DateTimeStyles.None, out date))
        {
            throw new InvalidOperationException($"Неверная дата «{dateText}». Используйте формат дд.ММ.гггг");
        }

        if (!TimeSpan.TryParse(timeText, CultureInfo.InvariantCulture, out var time)
            && !TimeSpan.TryParse(timeText, CultureInfo.CurrentCulture, out time))
        {
            time = TimeSpan.Zero;
        }

        var local = date.Date + time;
        return new DateTimeOffset(local, TimeZoneInfo.Local.GetUtcOffset(local));
    }

    private static (string Message, MessageBoxImage Icon) BuildCompletionDialog(InjectionResult result)
    {
        if (result.Success)
        {
            return ("Эмуляция завершена. Рекомендуется перезагрузка Windows.", MessageBoxImage.Information);
        }

        if (result.CoreSuccess)
        {
            var failed = string.Join(", ", result.FailedSteps.Select(s => s.StepName));
            return (
                "Реестр и валидация записаны успешно.\n\n"
                + "Не удалось (не критично на живой Windows): " + failed + ".\n\n"
                + "System.evtx / Security.evtx часто заблокированы службой Event Log. "
                + "Для USBDeview и UsbForensicAudit этого достаточно — см. журнал на вкладке «Обзор».",
                MessageBoxImage.Warning);
        }

        return ("Эмуляция завершена с ошибками — см. журнал на вкладке «Обзор».", MessageBoxImage.Warning);
    }

    private static string NormalizeHex(string value, int length)
    {
        var cleaned = value.Replace("0x", "", StringComparison.OrdinalIgnoreCase)
            .Replace(":", "", StringComparison.Ordinal)
            .Trim();
        if (cleaned.Length == 0)
        {
            throw new InvalidOperationException("VID/PID не задан.");
        }

        return cleaned.PadLeft(length, '0')[..length].ToUpperInvariant();
    }

    private static string GenerateSerial()
    {
        const string chars = "0123456789ABCDEF";
        return new string(Enumerable.Range(0, 12).Select(_ => chars[Random.Shared.Next(chars.Length)]).ToArray());
    }

    private static string GenerateVsn() =>
        Random.Shared.Next(0x10000000, 0x7FFFFFFF).ToString("X8", CultureInfo.InvariantCulture);

    private void AppendLog(string line)
    {
        var entry = $"[{DateTime.Now:HH:mm:ss}] {line}{Environment.NewLine}";
        ActivityLogTextBox.AppendText(entry);
        ActivityLogTextBox.CaretIndex = ActivityLogTextBox.Text.Length;
        ActivityLogTextBox.ScrollToEnd();
    }
}
