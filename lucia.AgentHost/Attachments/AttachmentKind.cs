namespace lucia.AgentHost.Attachments;

/// <summary>How an attachment reaches the model: as an image, as text, or only by name.</summary>
public enum AttachmentKind
{
    Image,
    Text,
    Document,
    Other,
}
