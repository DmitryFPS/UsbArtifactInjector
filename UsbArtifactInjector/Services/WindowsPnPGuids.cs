namespace UsbArtifactInjector.Services;

/// <summary>
/// OS-defined PnP GUIDs (Microsoft DDK). Stable across Windows 10/11 — safe to hardcode.
/// </summary>
internal static class WindowsPnPGuids
{
    /// <summary>Setup Class USB — Enum\USB ClassGUID, Security 6416 ClassId for USB.</summary>
    public const string UsbSetupClass = "{36fc9e60-c465-11cf-8056-444553540000}";

    /// <summary>Device Interface USB device — Control\DeviceClasses links.</summary>
    public const string UsbDeviceInterface = "{a5dcbf10-6530-11d2-901f-00c04fb951ed}";

    public const string DiskDriveSetupClass = "{53f56307-b6bf-11d0-94f2-00a0c91efb8b}";
    public const string CdRomSetupClass = "{53f56308-b6bf-11d0-94f2-00a0c91efb8b}";

    public const string DeviceDatesPropertySet = "{83da6326-97a6-4088-9453-a1923f573b29}";
}
