namespace LuciaMemberApp.Services.DeviceTools;

public sealed class MemberDevicePolicy
{
    public Dictionary<string, DeviceToolRule> Tools { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public List<string>? AllowedApps { get; set; }
}
