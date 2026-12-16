namespace lucia.AgentHost.Attachments;

/// <summary>An upload went past <see cref="AttachmentOptions.MaxBytes"/>.</summary>
public sealed class AttachmentTooLargeException(long maxBytes)
    : Exception($"Attachments can be at most {maxBytes / (1024 * 1024)} MB.")
{
    public long MaxBytes { get; } = maxBytes;
}
