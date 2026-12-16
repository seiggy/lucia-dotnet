namespace lucia.Agents.Family;

/// <summary>
/// Who may run code directly on their own device. Device tools that do (a shell, a skill's
/// scripts) are for administrators and for members an administrator allowed. Everyone else runs
/// code only in the isolated sandbox tool, which has no access to the device's files or network.
/// </summary>
public static class HostCodeExecution
{
    public static readonly IReadOnlySet<string> Tools = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "RunShellCommand",
        "RunSkillScript",
    };

    public const string RefusalMessage =
        "Running code directly on this device isn't allowed for this member. Use the isolated sandbox tool instead if it's available, or ask an administrator to allow host code execution under Family.";

    public static bool IsAllowed(FamilyMember member) =>
        member.Role == FamilyRole.Administrator || member.AllowHostCodeExecution;

    public static bool IsHostCodeTool(string toolName) => Tools.Contains(toolName);
}
