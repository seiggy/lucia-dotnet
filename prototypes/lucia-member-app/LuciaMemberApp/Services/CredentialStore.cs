using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LuciaMemberApp.Models;

namespace LuciaMemberApp.Services;

/// <summary>
/// PROTOTYPE storage: DPAPI-protected file on Windows, owner-only file elsewhere.
/// A shipping app should use Keychain, Keystore, or libsecret.
/// </summary>
public static class CredentialStore
{
    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "LuciaMemberApp",
        "prototype-credentials.bin");

    public static SavedCredentials? Load()
    {
        if (!File.Exists(FilePath))
        {
            return null;
        }

        try
        {
            var bytes = File.ReadAllBytes(FilePath);
            if (OperatingSystem.IsWindows())
            {
                bytes = ProtectedData.Unprotect(bytes, null, DataProtectionScope.CurrentUser);
            }
            return JsonSerializer.Deserialize<SavedCredentials>(bytes);
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException)
        {
            Clear();
            return null;
        }
    }

    public static void Save(SavedCredentials credentials)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(credentials));
        if (OperatingSystem.IsWindows())
        {
            File.WriteAllBytes(FilePath, ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser));
            return;
        }

        File.WriteAllBytes(FilePath, bytes);
        File.SetUnixFileMode(FilePath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
    }

    public static void Clear() => File.Delete(FilePath);
}
