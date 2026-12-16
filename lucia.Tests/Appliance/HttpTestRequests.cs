using System.Globalization;
using System.Text;

namespace lucia.Tests.Appliance;

/// <summary>
/// Reads one whole HTTP request, body included, for fake servers on a socket. Closing a socket
/// with unread bytes resets the connection on Windows, and HttpClient may send a POST's body in a
/// separate write from its headers (chunked when the length isn't known), so a single read isn't enough.
/// </summary>
internal static class HttpTestRequests
{
    public static async Task<string> ReadAsync(Stream stream, CancellationToken cancellationToken = default)
    {
        var received = new List<byte>();
        var buffer = new byte[8192];
        int headerEnd;
        while ((headerEnd = IndexOfHeaderEnd(received)) < 0)
        {
            var read = await stream.ReadAsync(buffer, cancellationToken);
            if (read == 0)
            {
                return Encoding.UTF8.GetString([.. received]);
            }
            received.AddRange(buffer.AsSpan(0, read));
        }
        var headers = Encoding.ASCII.GetString([.. received.Take(headerEnd)]);
        var length = headers.Split("\r\n")
            .Select(line => line.Split(':', 2))
            .Where(pair => pair.Length == 2 && pair[0].Trim().Equals("Content-Length", StringComparison.OrdinalIgnoreCase))
            .Select(pair => int.Parse(pair[1].Trim(), CultureInfo.InvariantCulture))
            .FirstOrDefault();
        var chunked = headers.Contains("Transfer-Encoding: chunked", StringComparison.OrdinalIgnoreCase);
        while (chunked ? !EndsWithLastChunk(received) : received.Count - headerEnd - 4 < length)
        {
            var read = await stream.ReadAsync(buffer, cancellationToken);
            if (read == 0)
            {
                break;
            }
            received.AddRange(buffer.AsSpan(0, read));
        }
        return Encoding.UTF8.GetString([.. received]);
    }

    // A chunked body ends with a zero-length chunk: 0, CRLF, then the empty trailer line.
    private static bool EndsWithLastChunk(List<byte> bytes) =>
        bytes.Count >= 5 && Encoding.ASCII.GetString([.. bytes.TakeLast(5)]) == "0\r\n\r\n";

    private static int IndexOfHeaderEnd(List<byte> bytes)
    {
        for (var i = 3; i < bytes.Count; i++)
        {
            if (bytes[i - 3] == '\r' && bytes[i - 2] == '\n' && bytes[i - 1] == '\r' && bytes[i] == '\n')
            {
                return i - 3;
            }
        }
        return -1;
    }
}
