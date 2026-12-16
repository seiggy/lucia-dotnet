namespace LuciaMemberApp.Models;

/// <summary>An uploaded attachment, from POST /api/me/attachments. Kind is image, text, document, or other.</summary>
public sealed record AttachmentInfo(string Id, string Name, string MediaType, long Size, string Kind, int? Pages, int TextLength);
