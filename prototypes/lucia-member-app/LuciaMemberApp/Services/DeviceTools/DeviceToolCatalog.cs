namespace LuciaMemberApp.Services.DeviceTools;

/// <summary>
/// The tools this platform offers. Windows has computer use; other platforms have none yet.
/// </summary>
public static class DeviceToolCatalog
{
    public static string Platform =>
        OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "macos" : "linux";

    public static IReadOnlyList<DeviceTool> Create(Func<IReadOnlyList<string>> allowedApps)
    {
#if WINDOWS
        return new Windows.WindowsComputerUse(allowedApps).Tools;
#else
        return [];
#endif
    }
}
