namespace lucia.AgentHost.Attachments;

/// <summary>Where attachments live, how big they may be, and how long they're kept.</summary>
public sealed class AttachmentOptions
{
    public const string SectionName = "Attachments";

    /// <summary>The folder for attachments; null means data/attachments under the app.</summary>
    public string? Path { get; set; }

    /// <summary>The largest file a member may attach.</summary>
    public long MaxBytes { get; set; } = 300L * 1024 * 1024;

    public int MaxPerMessage { get; set; } = 10;

    /// <summary>Attachments are deleted after this long, like app chat history.</summary>
    public TimeSpan Retention { get; set; } = TimeSpan.FromDays(7);

    /// <summary>How much of the attachments' text goes into the message itself; the assistant reads the rest with ReadAttachment.</summary>
    public int InlineCharacters { get; set; } = 40_000;
}
