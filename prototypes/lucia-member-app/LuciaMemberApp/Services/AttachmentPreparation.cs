using Avalonia.Media.Imaging;

namespace LuciaMemberApp.Services;

/// <summary>
/// Gets files ready to attach: their media type, a thumbnail for images, and smaller copies of
/// big photos (at most 2048 px, JPEG, or PNG for PNGs) so every vision model accepts them.
/// </summary>
public static class AttachmentPreparation
{
    /// <summary>The server's limits; it enforces them too.</summary>
    public const long MaxBytes = 300L * 1024 * 1024;
    public const int MaxPerMessage = 10;

    private const int MaxImageSide = 2048;
    private const long LargeImageBytes = 4L * 1024 * 1024;

    /// <summary>Images up to this size are read into memory to resize them; bigger ones upload as files.</summary>
    public const long MaxImageInMemory = 64L * 1024 * 1024;

    private static readonly Dictionary<string, string> MediaTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        [".png"] = "image/png", [".jpg"] = "image/jpeg", [".jpeg"] = "image/jpeg", [".gif"] = "image/gif", [".webp"] = "image/webp",
        [".bmp"] = "image/bmp", [".heic"] = "image/heic", [".heif"] = "image/heif",
        [".pdf"] = "application/pdf", [".txt"] = "text/plain", [".md"] = "text/markdown", [".csv"] = "text/csv", [".json"] = "application/json",
        [".docx"] = "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        [".xlsx"] = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
        [".pptx"] = "application/vnd.openxmlformats-officedocument.presentationml.presentation",
    };

    public static string MediaType(string name) =>
        MediaTypes.TryGetValue(Path.GetExtension(name), out var type) ? type : "application/octet-stream";

    public static bool IsImage(string name) => MediaType(name).StartsWith("image/", StringComparison.Ordinal);

    /// <summary>The image to upload. Small, common images go as they are; the rest are re-encoded.</summary>
    public static (byte[] Data, string Name, string MediaType) PrepareImage(byte[] data, string name)
    {
        var extension = Path.GetExtension(name).ToLowerInvariant();
        Bitmap bitmap;
        try
        {
            bitmap = new Bitmap(new MemoryStream(data));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
#if IOS
            // iPhone photos are often HEIC, which models don't take and Avalonia can't decode.
            if (LuciaMemberApp.Platforms.iOS.PhoneImages.ToJpeg(data) is { } jpeg)
            {
                return PrepareImage(jpeg, Path.ChangeExtension(name, ".jpg"));
            }
#endif
            return (data, name, MediaType(name));
        }

        using (bitmap)
        {
            var size = bitmap.PixelSize;
            var common = extension is ".png" or ".jpg" or ".jpeg" or ".webp" or ".gif";
            if (common && data.Length <= LargeImageBytes && Math.Max(size.Width, size.Height) <= MaxImageSide)
            {
                return (data, name, MediaType(name));
            }

            var scale = Math.Min(1, (double)MaxImageSide / Math.Max(size.Width, size.Height));
            using var scaled = bitmap.CreateScaledBitmap(
                new Avalonia.PixelSize(Math.Max(1, (int)(size.Width * scale)), Math.Max(1, (int)(size.Height * scale))),
                BitmapInterpolationMode.HighQuality);
            using var output = new MemoryStream();
            if (extension == ".png")
            {
                scaled.Save(output, new PngBitmapEncoderOptions());
                return (output.ToArray(), name, "image/png");
            }
            scaled.Save(output, new JpegBitmapEncoderOptions { Quality = 85 });
            return (output.ToArray(), Path.ChangeExtension(name, ".jpg"), "image/jpeg");
        }
    }

    public static Bitmap? Thumbnail(byte[] data)
    {
        try
        {
            return Bitmap.DecodeToWidth(new MemoryStream(data), 160, BitmapInterpolationMode.MediumQuality);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return null;
        }
    }

    public static string SizeText(long bytes) =>
        bytes >= 1024 * 1024 ? $"{bytes / (1024d * 1024):0.#} MB" : $"{Math.Max(1, bytes / 1024)} KB";
}
