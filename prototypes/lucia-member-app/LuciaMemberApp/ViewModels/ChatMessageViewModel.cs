namespace LuciaMemberApp.ViewModels;

/// <summary>
/// One line in the chat transcript: the member, Lucia, or (kind "tool", "tool-failed",
/// "tool-declined") something Lucia did or tried to do on this device.
/// </summary>
public sealed class ChatMessageViewModel(string text, bool isUser, string kind = "llm", bool needsInput = false)
{
    public string Text { get; } = text;

    public bool IsUser { get; } = isUser;

    public bool IsActivity => Kind.StartsWith("tool", StringComparison.Ordinal);

    public bool IsAssistant => !IsUser && !IsActivity;

    public bool IsProblem => Kind is "refused" or "error";

    public bool IsActivityDone => Kind == "tool";

    public bool IsActivityStopped => Kind is "tool-failed" or "tool-declined";

    public bool NeedsInput { get; } = needsInput;

    public string Kind { get; } = kind;

    public string? Note => Kind switch
    {
        "command" => "Ran a home command",
        "refused" => "Not done",
        "error" => "Couldn't finish",
        "waiting" => "Paused",
        _ => NeedsInput ? "Lucia is waiting for your answer" : null,
    };

    public bool HasNote => Note is not null;

    /// <summary>Files the member sent with this message, shown in their bubble.</summary>
    public IReadOnlyList<PendingAttachmentViewModel> Attachments { get; init; } = [];

    public bool HasAttachments => Attachments.Count > 0;

    public bool HasText => Text.Length > 0;
}
