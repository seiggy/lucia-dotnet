namespace LuciaMemberApp.Services;

/// <summary>
/// Who this device is to Lucia: a stable id, the platform, and a default name the member can
/// change in Settings. The member's other devices show the name and target the id.
/// </summary>
public static class DeviceIdentity
{
    public static string Id { get; private set; } = CreateId();

    /// <summary>The Windows preview of the iPhone layout: its own device, with no computer tools.</summary>
    public static bool IsPhonePreview { get; private set; }

    public static void UsePhonePreview()
    {
        IsPhonePreview = true;
        Id = $"phone-preview-{Environment.MachineName}".ToLowerInvariant();
    }

    public static string Platform =>
        OperatingSystem.IsIOS() || IsPhonePreview ? "ios" : OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "macos" : "linux";

    public static string DefaultName =>
#if IOS
        UIKit.UIDevice.CurrentDevice.Name;
#else
        IsPhonePreview ? "iPhone (preview)" : Environment.MachineName;
#endif

    /// <summary>This device's IANA time zone; the server reads IANA names on every platform, and Windows names its zones differently.</summary>
    public static string TimeZone =>
        TimeZoneInfo.Local.HasIanaId ? TimeZoneInfo.Local.Id
        : TimeZoneInfo.TryConvertWindowsIdToIanaId(TimeZoneInfo.Local.Id, out var iana) ? iana
        : "UTC";

    private static string CreateId()
    {
#if IOS
        // Stable while any app from this vendor stays installed on the phone.
        return $"ios-{UIKit.UIDevice.CurrentDevice.IdentifierForVendor?.AsString() ?? Guid.NewGuid().ToString()}".ToLowerInvariant();
#else
        return $"desktop-{Environment.MachineName}";
#endif
    }
}
