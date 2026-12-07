using System.Text.Json;
using System.Text.RegularExpressions;
using LuciaMemberApp.Models;

namespace LuciaMemberApp.ViewModels;

/// <summary>
/// A guardian-approval request, shaped for reading: who asked, for what, with which details.
/// </summary>
public sealed partial class ActionItemViewModel(ActionRequestView view)
{
    public ActionRequestView View { get; } = view;

    public string Action { get; } = Humanize(view.CapabilityId);

    public string Requester { get; } = view.Requester.DisplayName ?? "A family member";

    public string Agent { get; } = view.AgentId is null ? "Lucia" : Humanize(view.AgentId.Replace("-agent", string.Empty, StringComparison.Ordinal));

    public string Details { get; } = DescribeArguments(view.Arguments);

    public bool HasDetails => Details.Length > 0;

    public DateTime CreatedAt => View.CreatedAt;

    public string Expires
    {
        get
        {
            var left = View.ExpiresAt.ToUniversalTime() - DateTime.UtcNow;
            return left <= TimeSpan.Zero ? "Expired" : left.TotalMinutes < 1 ? "Expires in under a minute" : $"Expires in {(int)left.TotalMinutes} min";
        }
    }

    public string StatusText => View.Status switch
    {
        "AwaitingDecision" => "Waiting for a guardian",
        "Approved" => "Approved. Ask again to do it",
        "Executing" => "Running",
        "Succeeded" => "Done",
        _ => View.Status,
    };

    public bool IsPending => View.Status is "AwaitingDecision" or "Approved" or "Executing";

    public bool IsPositive => View.Status is "Succeeded";

    public bool IsNegative => View.Status is "Denied" or "Failed";

    private static string DescribeArguments(JsonElement arguments) =>
        arguments.ValueKind != JsonValueKind.Object
            ? string.Empty
            : string.Join("  ·  ", arguments.EnumerateObject().Select(p => $"{Humanize(p.Name).ToLowerInvariant()}: {Value(p.Value)}"));

    private static string Value(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString()!,
        JsonValueKind.Array or JsonValueKind.Object => value.GetRawText(),
        _ => value.ToString(),
    };

    private static string Humanize(string identifier)
    {
        var words = WordBoundary().Replace(identifier.Replace("Async", string.Empty, StringComparison.Ordinal), " $1").Replace('-', ' ').Replace('_', ' ').Trim();
        return words.Length == 0 ? identifier : char.ToUpperInvariant(words[0]) + words[1..].ToLowerInvariant();
    }

    [GeneratedRegex("(?<=[a-z0-9])([A-Z])")]
    private static partial Regex WordBoundary();
}
