using System.Globalization;
using LuciaMemberApp.Models;

namespace LuciaMemberApp.ViewModels;

/// <summary>One row of the usage breakdown, with its share of the month's spend as a bar.</summary>
public sealed class UsageSliceViewModel(UsageSlice slice, decimal monthCost, bool isAgent)
{
    public string Label { get; } = isAgent ? AgentName(slice.Key, slice.Label) : slice.Label;

    public string Cost { get; } = slice.CostUsd.ToString("$0.00##", CultureInfo.InvariantCulture);

    public double Share { get; } = monthCost > 0 ? (double)(slice.CostUsd / monthCost) : 0;

    public string ShareText => Share > 0 ? $"{Share:P0}" : "free";

    public string Detail { get; } = $"{slice.Calls:N0} calls  ·  {slice.InputTokens + slice.OutputTokens:N0} tokens";

    // "light-agent" -> "Light agent"; the V2 coordinator reads as "Assistant".
    private static string AgentName(string key, string label) => key switch
    {
        "" => "Other",
        "assistant" or "lucia-assistant" => "Assistant",
        _ => Sentence(label.Replace('-', ' ').Replace('_', ' ')),
    };

    private static string Sentence(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];
}
