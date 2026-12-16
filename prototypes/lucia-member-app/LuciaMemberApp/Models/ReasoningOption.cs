namespace LuciaMemberApp.Models;

/// <summary>A reasoning level the member can pick; null Value lets the model decide.</summary>
public sealed record ReasoningOption(string? Value, string Label)
{
    public static IReadOnlyList<ReasoningOption> All { get; } =
    [
        new(null, "Model default"),
        new("low", "Think less (faster)"),
        new("medium", "Think more"),
        new("high", "Think hard"),
        new("extra-high", "Think hardest"),
    ];

    public override string ToString() => Label;
}
