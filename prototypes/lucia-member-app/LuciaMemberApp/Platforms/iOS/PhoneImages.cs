using Foundation;
using UIKit;

namespace LuciaMemberApp.Platforms.iOS;

/// <summary>Converts photos iOS stores as HEIC into JPEG, which every vision model takes.</summary>
public static class PhoneImages
{
    public static byte[]? ToJpeg(byte[] data) =>
        UIImage.LoadFromData(NSData.FromArray(data)) is { } image ? image.AsJPEG(0.85f)?.ToArray() : null;
}
