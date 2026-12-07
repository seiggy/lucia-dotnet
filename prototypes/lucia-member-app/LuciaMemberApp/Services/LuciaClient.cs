using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using LuciaMemberApp.Models;

namespace LuciaMemberApp.Services;

/// <summary>
/// Thin client for the member endpoints described in docs/member-app-api.md.
/// </summary>
public sealed class LuciaClient
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly HttpClient _http;

    public LuciaClient(SavedCredentials credentials)
    {
        _http = CreateHttp(credentials.Server);
        if (credentials.ApiKey is not null)
        {
            _http.DefaultRequestHeaders.Add("X-API-Key", credentials.ApiKey);
        }
        else if (credentials.AccessToken is not null)
        {
            _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", credentials.AccessToken);
        }
    }

    public static async Task<PairingResult> RedeemAsync(string server, string code, string? deviceName, CancellationToken ct = default)
    {
        using var http = CreateHttp(server);
        var response = await http.PostAsJsonAsync("api/pairing/redeem", new { code, deviceName }, Json, ct);
        if (response.StatusCode == HttpStatusCode.TooManyRequests)
        {
            throw new LuciaApiException("Too many attempts. Wait a minute, then try again.");
        }
        if (response.StatusCode == HttpStatusCode.BadRequest)
        {
            throw new LuciaApiException("That code is invalid, expired, or already used. Ask an administrator for a new one.");
        }
        await EnsureSuccessAsync(response, ct);
        return (await response.Content.ReadFromJsonAsync<PairingResult>(Json, ct))!;
    }

    public static async Task<OidcAppSettings?> GetOidcAppAsync(string server, CancellationToken ct = default)
    {
        using var http = CreateHttp(server);
        var response = await http.GetAsync("api/auth/oidc/app", ct);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
        await EnsureSuccessAsync(response, ct);
        return await response.Content.ReadFromJsonAsync<OidcAppSettings>(Json, ct);
    }

    public Task<MemberSummary> GetMeAsync(CancellationToken ct = default) => GetAsync<MemberSummary>("api/me", ct);

    public Task<List<ActionRequestView>> GetApprovalsAsync(CancellationToken ct = default) =>
        GetAsync<List<ActionRequestView>>("api/me/approvals", ct);

    public Task<List<ActionRequestView>> GetRequestsAsync(CancellationToken ct = default) =>
        GetAsync<List<ActionRequestView>>("api/me/requests?limit=50", ct);

    public Task<List<ModelOption>> GetModelsAsync(CancellationToken ct = default) => GetAsync<List<ModelOption>>("api/me/models", ct);

    public Task<UsageReport> GetUsageAsync(CancellationToken ct = default) => GetAsync<UsageReport>("api/me/usage?limit=25", ct);

    public Task<List<SessionSummary>> GetSessionsAsync(bool archived = false, CancellationToken ct = default) =>
        GetAsync<List<SessionSummary>>(archived ? "api/me/sessions?archived=true" : "api/me/sessions", ct);

    public async Task ArchiveSessionAsync(string conversationId, CancellationToken ct = default)
    {
        using var response = await _http.PostAsync($"api/me/sessions/{Uri.EscapeDataString(conversationId)}/archive", null, ct);
        await EnsureSuccessAsync(response, ct);
    }

    public async Task UnarchiveSessionAsync(string conversationId, CancellationToken ct = default)
    {
        using var response = await _http.DeleteAsync($"api/me/sessions/{Uri.EscapeDataString(conversationId)}/archive", ct);
        await EnsureSuccessAsync(response, ct);
    }

    public Task<List<SessionTurn>> GetSessionAsync(string conversationId, CancellationToken ct = default) =>
        GetAsync<List<SessionTurn>>($"api/me/sessions/{Uri.EscapeDataString(conversationId)}", ct);

    public Task<List<KnowledgeEntry>> GetKnowledgeAsync(string? query, CancellationToken ct = default) =>
        GetAsync<List<KnowledgeEntry>>(
            string.IsNullOrWhiteSpace(query) ? "api/me/knowledge" : $"api/me/knowledge?query={Uri.EscapeDataString(query)}", ct);

    public async Task ForgetAsync(KnowledgeEntry entry, CancellationToken ct = default)
    {
        var response = await _http.DeleteAsync(
            $"api/me/knowledge/{Uri.EscapeDataString(entry.ProfileId)}/{Uri.EscapeDataString(entry.Key)}", ct);
        if (response.StatusCode != HttpStatusCode.NotFound)
        {
            await EnsureSuccessAsync(response, ct);
        }
    }

    public async Task DecideAsync(string actionId, bool approve, CancellationToken ct = default)
    {
        var response = await _http.PostAsync($"api/me/approvals/{Uri.EscapeDataString(actionId)}/{(approve ? "approve" : "deny")}", null, ct);
        if (response.StatusCode == HttpStatusCode.Conflict)
        {
            throw new LuciaApiException("Someone already decided this request, or it expired.");
        }
        await EnsureSuccessAsync(response, ct);
    }

    public async Task<ConversationReply> SendAsync(string text, string? conversationId, object? device = null, string? modelProviderId = null, CancellationToken ct = default)
    {
        var body = new
        {
            text,
            context = new { conversationId, deviceId = $"desktop-{Environment.MachineName}", timestamp = DateTimeOffset.Now },
            device,
            modelProviderId,
        };
        using var request = new HttpRequestMessage(HttpMethod.Post, "api/me/conversation") { Content = JsonContent.Create(body, options: Json) };
        return await ReadReplyAsync(request, conversationId, ct);
    }

    /// <summary>Posts what the device did with a parked call; returns the next call or the reply.</summary>
    public async Task<ConversationReply> PostToolResultAsync(string runId, string callId, string status, string output, CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"api/me/conversation/runs/{Uri.EscapeDataString(runId)}/results")
        {
            Content = JsonContent.Create(new { callId, status, output }, options: Json),
        };
        return await ReadReplyAsync(request, null, ct);
    }

    public async Task StopRunAsync(string runId, CancellationToken ct = default)
    {
        using var response = await _http.DeleteAsync($"api/me/conversation/runs/{Uri.EscapeDataString(runId)}", ct);
    }

    private async Task<ConversationReply> ReadReplyAsync(HttpRequestMessage request, string? conversationId, CancellationToken ct)
    {
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        await EnsureSuccessAsync(response, ct);

        if (response.Content.Headers.ContentType?.MediaType != "text/event-stream")
        {
            return (await response.Content.ReadFromJsonAsync<ConversationReply>(Json, ct))!;
        }

        // Fallback path: metadata, then done or error events.
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(ct));
        string? eventName = null;
        while (await reader.ReadLineAsync(ct) is { } line)
        {
            if (line.StartsWith("event: ", StringComparison.Ordinal))
            {
                eventName = line[7..];
            }
            else if (line.StartsWith("data: ", StringComparison.Ordinal))
            {
                using var data = JsonDocument.Parse(line[6..]);
                var root = data.RootElement;
                if (eventName == "done")
                {
                    return new ConversationReply(
                        "llm",
                        root.GetProperty("text").GetString() ?? string.Empty,
                        root.TryGetProperty("conversationId", out var id) ? id.GetString() : conversationId,
                        root.TryGetProperty("needsInput", out var needs) && needs.GetBoolean());
                }
                if (eventName == "error")
                {
                    return new ConversationReply("error", root.GetProperty("error").GetString() ?? "Something went wrong.", conversationId, false);
                }
            }
        }
        return new ConversationReply("error", "The reply ended before Lucia finished.", conversationId, false);
    }

    private async Task<T> GetAsync<T>(string path, CancellationToken ct)
    {
        var response = await _http.GetAsync(path, ct);
        await EnsureSuccessAsync(response, ct);
        return (await response.Content.ReadFromJsonAsync<T>(Json, ct))!;
    }

    private static HttpClient CreateHttp(string server) => new(LocalCertificatePins.CreateHandler())
    {
        BaseAddress = new Uri(server.TrimEnd('/') + "/"),
        Timeout = TimeSpan.FromMinutes(2),
    };

    private static async Task EnsureSuccessAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }
        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            throw new LuciaAuthException();
        }

        string? error = null;
        try
        {
            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            error = body.RootElement.TryGetProperty("error", out var e) ? e.GetString() : null;
        }
        catch (JsonException)
        {
            // Not a JSON error body; the status line below is the best description.
        }
        throw new LuciaApiException(error ?? $"Lucia returned {(int)response.StatusCode} {response.ReasonPhrase}.");
    }
}



