using System.Text.Json;
using System.Text.Json.Serialization;

namespace LuciaMemberApp.Services.DeviceTools;

/// <summary>
/// The device owner's rules, from %ProgramData%\Lucia\device-policy.json. An administrator
/// creates the file so standard users can read it but not change it. With no file, every tool
/// is offered and changes ask first. The server's rules for the member still apply on top.
/// </summary>
public sealed class DevicePolicy
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    public static string FilePath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Lucia", "device-policy.json");

    public DeviceToolRule DefaultRule { get; set; } = DeviceToolRule.Ask;

    public List<string> AllowedApps { get; set; } = ["notepad", "calc", "mspaint", "ms-settings:"];

    public Dictionary<string, MemberDevicePolicy> Members { get; set; } = new(StringComparer.Ordinal);

    public static DevicePolicy Load()
    {
        try
        {
            return File.Exists(FilePath)
                ? JsonSerializer.Deserialize<DevicePolicy>(File.ReadAllText(FilePath), Json) ?? new DevicePolicy()
                : new DevicePolicy();
        }
        catch (JsonException)
        {
            // A broken policy file must not open everything up.
            return new DevicePolicy { DefaultRule = DeviceToolRule.Deny, AllowedApps = [] };
        }
    }

    public DeviceToolRule RuleFor(string memberId, string toolName) =>
        Members.TryGetValue(memberId, out var member) && member.Tools.TryGetValue(toolName, out var rule) ? rule : DefaultRule;

    public IReadOnlyList<string> AppsFor(string memberId) =>
        Members.TryGetValue(memberId, out var member) && member.AllowedApps is { } apps ? apps : AllowedApps;
}
