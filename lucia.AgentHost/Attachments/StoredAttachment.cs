using System.Text.Json.Serialization;

namespace lucia.AgentHost.Attachments;

/// <summary>A member's attached file. <see cref="TextLength"/> counts the characters read from it, if any.</summary>
public sealed record StoredAttachment(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("memberId")] string MemberId,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("mediaType")] string MediaType,
    [property: JsonPropertyName("size")] long Size,
    [property: JsonPropertyName("kind")] AttachmentKind Kind,
    [property: JsonPropertyName("createdAt")] DateTimeOffset CreatedAt,
    [property: JsonPropertyName("textLength")] int TextLength,
    [property: JsonPropertyName("pages")] int? Pages);
