namespace LuciaMemberApp.Services.DeviceTools;

/// <summary>
/// The tools this platform offers: computer use on Windows, sensors, timers, and alerts on an iPhone.
/// </summary>
public static class DeviceToolCatalog
{
    public static string Platform => DeviceIdentity.Platform;

    public static IReadOnlyList<DeviceTool> Create(Func<IReadOnlyList<string>> allowedApps)
    {
#if WINDOWS
        return DeviceIdentity.IsPhonePreview ? [] : new Windows.WindowsComputerUse(allowedApps).Tools;
#elif IOS
        return LuciaMemberApp.Platforms.iOS.PhoneDeviceTools.Create();
#else
        return [];
#endif
    }
}
