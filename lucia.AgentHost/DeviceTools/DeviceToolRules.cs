using System.Text.RegularExpressions;
using lucia.Agents.Harness;

namespace lucia.AgentHost.DeviceTools;

/// <summary>What a device may offer: a bounded number of tools with plain names the model can call.</summary>
public static partial class DeviceToolRules
{
    public const int MaxTools = 32;

    public const string Problem = "Send at most 32 device tools, named with letters, digits, and underscores.";

    public static bool AreValid(IReadOnlyCollection<DeviceToolDeclaration> tools) =>
        tools.Count <= MaxTools && tools.All(tool => ToolName().IsMatch(tool.Name));

    [GeneratedRegex("^[A-Za-z][A-Za-z0-9_]{0,63}$")]
    private static partial Regex ToolName();
}
