using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LuciaMemberApp.Models;
#if IOS
using Foundation;
using Security;
#endif

namespace LuciaMemberApp.Services;

/// <summary>
/// PROTOTYPE storage: the Keychain on iPhone, a DPAPI-protected file on Windows, and an
/// owner-only file elsewhere. A shipping desktop app should use the Keychain, Keystore, or libsecret.
/// </summary>
public static class CredentialStore
{
    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "LuciaMemberApp",
        "prototype-credentials.bin");

    public static SavedCredentials? Load()
    {
        var bytes = Read();
        if (bytes is null)
        {
            return null;
        }

        try
        {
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
        var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(credentials));
#if IOS
        SecKeyChain.Remove(KeychainQuery());
        var record = KeychainQuery();
        record.ValueData = NSData.FromArray(bytes);
        record.Accessible = SecAccessible.AfterFirstUnlockThisDeviceOnly;
        SecKeyChain.Add(record);
#else
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        if (OperatingSystem.IsWindows())
        {
            File.WriteAllBytes(FilePath, ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser));
            return;
        }

        File.WriteAllBytes(FilePath, bytes);
        File.SetUnixFileMode(FilePath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
#endif
    }

    public static void Clear()
    {
#if IOS
        SecKeyChain.Remove(KeychainQuery());
#else
        File.Delete(FilePath);
#endif
    }

    private static byte[]? Read()
    {
#if IOS
        var record = SecKeyChain.QueryAsRecord(KeychainQuery(), out var status);
        return status == SecStatusCode.Success ? record?.ValueData?.ToArray() : null;
#else
        return File.Exists(FilePath) ? File.ReadAllBytes(FilePath) : null;
#endif
    }

#if IOS
    // This device only, and never in backups: a restored phone pairs again.
    private static SecRecord KeychainQuery() => new(SecKind.GenericPassword) { Service = "lucia.member-app", Account = "credentials" };
#endif
}
