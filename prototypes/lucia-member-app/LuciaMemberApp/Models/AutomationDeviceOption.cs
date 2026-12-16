namespace LuciaMemberApp.Models;

/// <summary>A device an automation can run on, with the tools it offers; a null Id means no device.</summary>
public sealed record AutomationDeviceOption(string? Id, string Label, IReadOnlyList<string> Tools)
{
    public static AutomationDeviceOption None { get; } = new(null, "No device", []);

    public override string ToString() => Label;
}
