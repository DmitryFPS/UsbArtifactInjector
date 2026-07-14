# UsbArtifactInjector

**Эмуляция следов** подключения USB/Type-C устройств для **реального тестирования** forensic-инструментов в **Windows 10/11**. Зеркальная утилита к аудиторам (`USBDeview`, `USBDetector`, `UsbForensicAudit`): создаёт **согласованные** записи о подключении выбранного устройства.

**Версия:** 1.1.0

## Назначение

Проверка UsbForensicAudit, USBDeview, USBDetector и собственных DFIR-сценариев на изолированной VM или тестовом ПК — без физического USB-устройства.

## Возможности

### Реестр (все ControlSet + текущий)
- `Enum\USB`, `Enum\USBSTOR`, `Enum\SCSI`, `Enum\SWD\WPDBUSENUM` с transport-specific `CompatibleIDs` и `LocationPaths`
- PnP DevProperties **0064–0067** (USB, USBSTOR, SCSI, WPD)
- `Control\usbflags` — compact `{VID}{PID}{REV}` + `IgnoreHWSerNum{VID}{PID}`
- `Control\usbstor`, `DeviceContainers`, `DeviceClasses`
- `SOFTWARE\Microsoft\Windows Portable Devices\Devices` (MTP/WPD)
- `Services\USBSTOR\Enum` / `UASPStor\Enum` — **append**, без перезаписи существующих устройств
- `DeviceMigration` + `Setup\Upgrade\...\DeviceMigration`
- `MountedDevices` (буква, Volume GUID, VSN, MBR signature)

### SetupAPI
- Append-секции в `setupapi.dev.log`, `setupapi.app.log`, `setupapi.off.log`
- Реалистичный формат: `Section start`, `dvi: Device Instance ID`, DriverStore hardlink

### Event Log
- Kernel-PnP **410/420**, Security **6416**, Partition **1006**, Storage-Class **507**
- WPD-MTPClassDriver, DeviceSetupManager
- Per-channel RecordID, остановка Event Log для Security

### Профиль пользователя
- `MountPoints2` (+ CPC\Volume), `TypedPaths`, `AutoplayHandlers\KnownDevices`
- `Explorer\Portable Devices` (MTP)
- Recent LNK + Jump List artifact с VSN

### Качество
- **InjectionDepth**: RegistryOnly / Registry+SetupAPI / Full
- **Round-trip валидация** после записи (совместимость с UsbForensicAudit)
- Dry-run, резервная копия `.reg`, unit-тесты

## Сборка

```powershell
cd C:\Users\adm\IdeaProjects\UsbArtifactInjector
dotnet test
dotnet publish UsbArtifactInjector\UsbArtifactInjector.csproj -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true
```

Запуск — **от имени администратора**.

## Использование

1. Вкладка **Каталог устройств** — найти VID/PID
2. Вкладка **Параметры эмуляции** — serial, даты, transport, глубина
3. **Симуляция** или **Применить эмуляцию**
4. Проверить шаг **Валидация (round-trip)** в журнале
5. Перезагрузить Windows при необходимости

## Ограничения

- Не имитирует «подключено сейчас» (live WMI)
- Только для тестирования на **своих** системах / VM

## Связанные проекты

| Проект | Роль |
|--------|------|
| `UsbForensicAudit` | Чтение и корреляция артефактов |
| `USBTraceCleaner` | Удаление следов |
