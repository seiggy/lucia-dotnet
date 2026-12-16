using Velopack.Sources;

namespace LuciaMemberApp.Services.Updates;

/// <summary>
/// Velopack downloads through the same certificate pinning as the rest of the app, so updates
/// work from a Lucia server with its own self-signed certificate.
/// </summary>
public sealed class PinnedFileDownloader : IFileDownloader
{
    private static readonly HttpClient Http = new(LocalCertificatePins.CreateHandler()) { Timeout = Timeout.InfiniteTimeSpan };

    public async Task DownloadFile(string url, string targetFile, Action<int> progress, IDictionary<string, string>? headers, double timeout, CancellationToken cancelToken = default)
    {
        using var request = Request(url, headers);
        using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancelToken);
        response.EnsureSuccessStatusCode();
        var total = response.Content.Headers.ContentLength;
        await using var source = await response.Content.ReadAsStreamAsync(cancelToken);
        await using var target = File.Create(targetFile);
        var buffer = new byte[81920];
        long done = 0;
        int read;
        while ((read = await source.ReadAsync(buffer, cancelToken)) > 0)
        {
            await target.WriteAsync(buffer.AsMemory(0, read), cancelToken);
            done += read;
            if (total is > 0)
            {
                progress((int)(done * 100 / total.Value));
            }
        }
        progress(100);
    }

    public async Task<byte[]> DownloadBytes(string url, IDictionary<string, string>? headers, double timeout)
    {
        using var request = Request(url, headers);
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(timeout));
        using var response = await Http.SendAsync(request, limit.Token);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsByteArrayAsync(limit.Token);
    }

    public async Task<string> DownloadString(string url, IDictionary<string, string>? headers, double timeout)
    {
        using var request = Request(url, headers);
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(timeout));
        using var response = await Http.SendAsync(request, limit.Token);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(limit.Token);
    }

    private static HttpRequestMessage Request(string url, IDictionary<string, string>? headers)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.Add(HttpClientFileDownloader.UserAgent);
        foreach (var (name, value) in headers ?? new Dictionary<string, string>())
        {
            request.Headers.TryAddWithoutValidation(name, value);
        }
        return request;
    }
}
