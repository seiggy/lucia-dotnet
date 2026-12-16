using System.Text.Json;
using System.Text.RegularExpressions;

namespace lucia.AgentHost.Attachments;

/// <summary>
/// Members' attachments on disk: {member}/{id}.bin with its metadata (.json) and any text read
/// from it (.txt). Uploads stream to disk under the size limit, and files older than the
/// retention period are deleted.
/// </summary>
public sealed partial class AttachmentStore(AttachmentOptions options, TimeProvider time)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private readonly string _root = options.Path ?? Path.Combine(AppContext.BaseDirectory, "data", "attachments");

    public AttachmentOptions Options { get; } = options;

    public async Task<StoredAttachment> SaveAsync(string memberId, string name, string? mediaType, Stream content, CancellationToken ct)
    {
        RemoveExpired();
        var folder = MemberFolder(memberId);
        Directory.CreateDirectory(folder);
        var id = Guid.NewGuid().ToString("N");
        var safeName = SafeName(name);
        var (kind, type) = AttachmentTextExtractor.Classify(safeName, mediaType);
        var bin = Path.Combine(folder, id + ".bin");
        var partial = bin + ".partial";
        long size = 0;
        try
        {
            await using (var file = File.Create(partial))
            {
                var buffer = new byte[81920];
                int read;
                while ((read = await content.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                {
                    size += read;
                    if (size > Options.MaxBytes)
                    {
                        throw new AttachmentTooLargeException(Options.MaxBytes);
                    }
                    await file.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                }
            }
            File.Move(partial, bin);
        }
        catch
        {
            File.Delete(partial);
            throw;
        }

        var (text, pages) = AttachmentTextExtractor.Extract(bin, kind, safeName);
        if (text is null && kind is AttachmentKind.Text or AttachmentKind.Document)
        {
            kind = AttachmentKind.Other;
        }
        if (text is not null)
        {
            await File.WriteAllTextAsync(Path.Combine(folder, id + ".txt"), text, ct).ConfigureAwait(false);
        }
        var saved = new StoredAttachment(id, memberId, safeName, type, size, kind, time.GetUtcNow(), text?.Length ?? 0, pages);
        await File.WriteAllTextAsync(Path.Combine(folder, id + ".json"), JsonSerializer.Serialize(saved, Json), ct).ConfigureAwait(false);
        return saved;
    }

    /// <summary>The member's attachment, or null if it doesn't exist, expired, or belongs to someone else.</summary>
    public StoredAttachment? Find(string memberId, string id)
    {
        if (!AttachmentId().IsMatch(id) || !MemberIdPattern().IsMatch(memberId))
        {
            return null;
        }
        var meta = Path.Combine(MemberFolder(memberId), id + ".json");
        if (!File.Exists(meta))
        {
            return null;
        }
        var saved = JsonSerializer.Deserialize<StoredAttachment>(File.ReadAllText(meta), Json);
        return saved is not null && saved.MemberId == memberId && !IsExpired(saved) ? saved : null;
    }

    public Task<byte[]> ReadBytesAsync(StoredAttachment attachment, CancellationToken ct) =>
        File.ReadAllBytesAsync(Path.Combine(MemberFolder(attachment.MemberId), attachment.Id + ".bin"), ct);

    /// <summary>Up to <paramref name="length"/> characters of the attachment's text from <paramref name="offset"/>.</summary>
    public async Task<string> ReadTextAsync(StoredAttachment attachment, int offset, int length, CancellationToken ct)
    {
        var path = Path.Combine(MemberFolder(attachment.MemberId), attachment.Id + ".txt");
        if (!File.Exists(path))
        {
            return string.Empty;
        }
        var text = await File.ReadAllTextAsync(path, ct).ConfigureAwait(false);
        var start = Math.Clamp(offset, 0, text.Length);
        return text.Substring(start, Math.Min(Math.Max(length, 0), text.Length - start));
    }

    /// <summary>Deletes attachments past the retention period. Returns how many went.</summary>
    public int RemoveExpired()
    {
        if (!Directory.Exists(_root))
        {
            return 0;
        }
        var removed = 0;
        foreach (var meta in Directory.EnumerateFiles(_root, "*.json", SearchOption.AllDirectories))
        {
            StoredAttachment? saved;
            try
            {
                saved = JsonSerializer.Deserialize<StoredAttachment>(File.ReadAllText(meta), Json);
            }
            catch (Exception ex) when (ex is JsonException or IOException)
            {
                continue;
            }
            if (saved is null || !IsExpired(saved))
            {
                continue;
            }
            var folder = Path.GetDirectoryName(meta)!;
            foreach (var extension in new[] { ".bin", ".txt", ".json" })
            {
                File.Delete(Path.Combine(folder, saved.Id + extension));
            }
            removed++;
        }
        return removed;
    }

    private bool IsExpired(StoredAttachment attachment) => time.GetUtcNow() - attachment.CreatedAt > Options.Retention;

    private string MemberFolder(string memberId) => MemberIdPattern().IsMatch(memberId)
        ? Path.Combine(_root, memberId)
        : throw new ArgumentException("Not a member id.", nameof(memberId));

    // Keeps the extension, drops any path, and limits the length.
    private static string SafeName(string name)
    {
        var file = Path.GetFileName(name.Replace('\\', '/').Split('/').Last()).Trim();
        if (file.Length == 0)
        {
            file = "attachment";
        }
        return file.Length <= 200 ? file : file[..(200 - Path.GetExtension(file).Length)] + Path.GetExtension(file);
    }

    [GeneratedRegex("^[a-f0-9]{32}$")]
    private static partial Regex AttachmentId();

    [GeneratedRegex("^[A-Za-z0-9_-]{1,64}$")]
    private static partial Regex MemberIdPattern();
}
