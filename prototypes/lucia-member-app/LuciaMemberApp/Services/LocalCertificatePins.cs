using System.Net;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;

namespace LuciaMemberApp.Services;

/// <summary>
/// PROTOTYPE trust-on-first-use for Lucia appliances, which serve a per-device self-signed
/// certificate. Only hosts on the local network qualify. The first certificate seen for a
/// host is pinned; a different one later is refused.
/// </summary>
public static class LocalCertificatePins
{
    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LuciaMemberApp", "prototype-pins.json");

    private static readonly Lock Gate = new();

    public static HttpMessageHandler CreateHandler() => new SocketsHttpHandler
    {
        SslOptions = new SslClientAuthenticationOptions { RemoteCertificateValidationCallback = Validate },
    };

    private static bool Validate(object sender, X509Certificate? certificate, X509Chain? chain, SslPolicyErrors errors)
    {
        if (errors == SslPolicyErrors.None)
        {
            return true;
        }

        var host = sender is SslStream stream ? stream.TargetHostName : null;
        if (certificate is null || string.IsNullOrEmpty(host) || !IsLocal(host))
        {
            return false;
        }

        var thumbprint = new X509Certificate2(certificate).GetCertHashString(System.Security.Cryptography.HashAlgorithmName.SHA256);
        lock (Gate)
        {
            var pins = Load();
            if (pins.TryGetValue(host, out var pinned))
            {
                return string.Equals(pinned, thumbprint, StringComparison.OrdinalIgnoreCase);
            }

            pins[host] = thumbprint;
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(pins));
            return true;
        }
    }

    private static bool IsLocal(string host)
    {
        if (host.EndsWith(".local", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        if (!IPAddress.TryParse(host, out var address))
        {
            return false;
        }

        var b = address.GetAddressBytes();
        return IPAddress.IsLoopback(address)
            || (b.Length == 4 && (b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168)))
            || address.IsIPv6LinkLocal || address.IsIPv6UniqueLocal;
    }

    private static Dictionary<string, string> Load()
    {
        try
        {
            return File.Exists(FilePath)
                ? JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(FilePath)) ?? []
                : [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}
