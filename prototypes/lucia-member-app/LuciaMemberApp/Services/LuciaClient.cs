using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.WebSockets;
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
    private readonly SavedCredentials _credentials;

    public LuciaClient(SavedCredentials credentials)
    {
        _credentials = credentials;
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

    public Task<SessionContext> GetSessionContextAsync(string conversationId, CancellationToken ct = default) =>
        GetAsync<SessionContext>($"api/me/sessions/{Uri.EscapeDataString(conversationId)}/context", ct);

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

    public Task<List<MeetingSummary>> GetMeetingsAsync(string? query, CancellationToken ct = default) =>
        GetAsync<List<MeetingSummary>>(
            string.IsNullOrWhiteSpace(query) ? "api/me/meetings" : $"api/me/meetings?query={Uri.EscapeDataString(query)}", ct);

    public Task<MeetingDetail> GetMeetingAsync(string id, CancellationToken ct = default) =>
        GetAsync<MeetingDetail>($"api/me/meetings/{Uri.EscapeDataString(id)}", ct);

    public async Task<MeetingDetail> UpdateMeetingAsync(string id, string title, string account, IEnumerable<MeetingSpeakerInfo> speakers, CancellationToken ct = default)
    {
        using var response = await _http.PutAsJsonAsync(
            $"api/me/meetings/{Uri.EscapeDataString(id)}",
            new { title, account, speakers = speakers.Select(s => new { s.Id, s.Label }) },
            Json,
            ct);
        await EnsureSuccessAsync(response, ct);
        return (await response.Content.ReadFromJsonAsync<MeetingDetail>(Json, ct))!;
    }

    /// <summary>Replaces the live transcript with the final pass; Lucia names enrolled voices and rewrites the notes.</summary>
    public async Task<MeetingDetail> ApplyFinalTranscriptAsync(string id, string engine, IReadOnlyList<LuciaMemberApp.Services.Meetings.FinalSegment> segments, IReadOnlyDictionary<string, string> voiceSamples, CancellationToken ct = default)
    {
        var body = new
        {
            engine,
            segments = segments.Select(s => new { s.Start, s.End, s.SpeakerId, s.Text }),
            speakers = segments.Select(s => s.SpeakerId).Distinct().Select(sid => new { id = sid, voiceSample = voiceSamples.GetValueOrDefault(sid) }),
        };
        using var response = await _http.PutAsJsonAsync($"api/me/meetings/{Uri.EscapeDataString(id)}/transcript", body, Json, ct);
        await EnsureSuccessAsync(response, ct);
        return (await response.Content.ReadFromJsonAsync<MeetingDetail>(Json, ct))!;
    }

    public async Task DeleteMeetingAsync(string id, CancellationToken ct = default)
    {
        using var response = await _http.DeleteAsync($"api/me/meetings/{Uri.EscapeDataString(id)}", ct);
        if (response.StatusCode != HttpStatusCode.NotFound)
        {
            await EnsureSuccessAsync(response, ct);
        }
    }

    /// <summary>Opens the live meeting socket with this device's sign-in and the pinned certificate.</summary>
    public async Task<ClientWebSocket> ConnectMeetingAsync(CancellationToken ct = default)
    {
        var socket = new ClientWebSocket();
        socket.Options.CollectHttpResponseDetails = true;
        if (_credentials.ApiKey is not null)
        {
            socket.Options.SetRequestHeader("X-API-Key", _credentials.ApiKey);
        }
        else if (_credentials.AccessToken is not null)
        {
            socket.Options.SetRequestHeader("Authorization", $"Bearer {_credentials.AccessToken}");
        }

        var uri = new UriBuilder(new Uri(_http.BaseAddress!, "api/me/meetings/live"));
        uri.Scheme = uri.Scheme == "https" ? "wss" : "ws";
        try
        {
            using var invoker = new HttpMessageInvoker(LocalCertificatePins.CreateHandler());
            await socket.ConnectAsync(uri.Uri, invoker, ct);
            return socket;
        }
        catch (WebSocketException) when (socket.HttpStatusCode == HttpStatusCode.Unauthorized)
        {
            socket.Dispose();
            throw new LuciaAuthException();
        }
        catch
        {
            socket.Dispose();
            throw;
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

    public Task<List<CustomAgentInfo>> GetAgentsAsync(CancellationToken ct = default) => GetAsync<List<CustomAgentInfo>>("api/me/agents", ct);

    /// <summary>Creates an agent, or changes the member's own when <paramref name="id"/> is set.</summary>
    public Task<CustomAgentInfo> SaveAgentAsync(string? id, object agent, CancellationToken ct = default) =>
        SendJsonAsync<CustomAgentInfo>(id is null ? HttpMethod.Post : HttpMethod.Put, id is null ? "api/me/agents" : $"api/me/agents/{Uri.EscapeDataString(id)}", agent, ct);

    public Task DeleteAgentAsync(string id, CancellationToken ct = default) => DeleteIgnoringMissingAsync($"api/me/agents/{Uri.EscapeDataString(id)}", ct);

    public Task<List<AutomationInfo>> GetAutomationsAsync(CancellationToken ct = default) => GetAsync<List<AutomationInfo>>("api/me/automations", ct);

    public Task<AutomationInfo> SaveAutomationAsync(string? id, object automation, CancellationToken ct = default) =>
        SendJsonAsync<AutomationInfo>(id is null ? HttpMethod.Post : HttpMethod.Put, id is null ? "api/me/automations" : $"api/me/automations/{Uri.EscapeDataString(id)}", automation, ct);

    public Task DeleteAutomationAsync(string id, CancellationToken ct = default) => DeleteIgnoringMissingAsync($"api/me/automations/{Uri.EscapeDataString(id)}", ct);

    /// <summary>Runs an automation now and waits for the result.</summary>
    public Task<AutomationRunInfo> RunAutomationAsync(string id, CancellationToken ct = default) =>
        SendJsonAsync<AutomationRunInfo>(HttpMethod.Post, $"api/me/automations/{Uri.EscapeDataString(id)}/run", null, ct);

    /// <summary>When a schedule runs next, and the coming week; throws with the server's reason when it isn't valid.</summary>
    public Task<SchedulePreview> PreviewScheduleAsync(string cron, string timeZone, CancellationToken ct = default) =>
        SendJsonAsync<SchedulePreview>(HttpMethod.Post, "api/me/automations/preview", new { cron, timeZone }, ct);

    public async Task MarkAutomationChatReadAsync(string conversationId, CancellationToken ct = default)
    {
        using var response = await _http.PostAsync($"api/me/automations/read/{Uri.EscapeDataString(conversationId)}", null, ct);
        if (response.StatusCode != HttpStatusCode.NotFound)
        {
            await EnsureSuccessAsync(response, ct);
        }
    }

    public Task<List<CapabilityInfo>> GetCapabilitiesAsync(CancellationToken ct = default) => GetAsync<List<CapabilityInfo>>("api/me/capabilities", ct);

    private async Task<T> SendJsonAsync<T>(HttpMethod method, string path, object? body, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, path) { Content = body is null ? null : JsonContent.Create(body, options: Json) };
        using var response = await _http.SendAsync(request, ct);
        await EnsureSuccessAsync(response, ct);
        return (await response.Content.ReadFromJsonAsync<T>(Json, ct))!;
    }

    private async Task DeleteIgnoringMissingAsync(string path, CancellationToken ct)
    {
        using var response = await _http.DeleteAsync(path, ct);
        if (response.StatusCode != HttpStatusCode.NotFound)
        {
            await EnsureSuccessAsync(response, ct);
        }
    }

    public async Task<ConversationReply> SendAsync(string text, string? conversationId, object? device = null, string? modelProviderId = null, string? reasoningEffort = null, IReadOnlyList<string>? attachments = null, string? agentId = null, CancellationToken ct = default)
    {
        var body = new
        {
            text,
            agentId,
            attachments = attachments ?? [],
            context = new { conversationId, deviceId = DeviceIdentity.Id, timestamp = DateTimeOffset.Now, timeZone = DeviceIdentity.TimeZone },
            device,
            modelProviderId,
            reasoningEffort,
        };
        using var request = new HttpRequestMessage(HttpMethod.Post, "api/me/conversation") { Content = JsonContent.Create(body, options: Json) };
        return await ReadReplyAsync(request, conversationId, ct);
    }

    /// <summary>Uploads one attachment, reporting progress from 0 to 1. Its id goes with the next message.</summary>
    public async Task<AttachmentInfo> UploadAttachmentAsync(Stream content, long length, string name, string mediaType, IProgress<double>? progress, CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"api/me/attachments?name={Uri.EscapeDataString(name)}")
        {
            Content = new ProgressStreamContent(content, length, progress),
        };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue(mediaType);
        using var response = await _http.SendAsync(request, ct);
        await EnsureSuccessAsync(response, ct);
        return (await response.Content.ReadFromJsonAsync<AttachmentInfo>(Json, ct))!;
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

    /// <summary>A run's next step for this device: what it still has to do, a pause, or the reply. Wakes a paused run.</summary>
    public async Task<ConversationReply> GetRunStepAsync(string runId, CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"api/me/conversation/runs/{Uri.EscapeDataString(runId)}");
        return await ReadReplyAsync(request, null, ct);
    }

    /// <summary>The member's answer to another device's consent request; returns the next step or the reply.</summary>
    public async Task<ConversationReply> AnswerConsentAsync(string runId, string callId, bool allow, CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"api/me/conversation/runs/{Uri.EscapeDataString(runId)}/consent")
        {
            Content = JsonContent.Create(new { callId, allow }, options: Json),
        };
        return await ReadReplyAsync(request, null, ct);
    }

    public Task<List<LinkedDeviceInfo>> GetDevicesAsync(CancellationToken ct = default) => GetAsync<List<LinkedDeviceInfo>>("api/me/devices", ct);

    /// <summary>Tells the server what this device offers the member's other devices.</summary>
    public async Task RegisterDeviceAsync(string deviceId, object registration, CancellationToken ct = default)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(ReadTimeout);
        using var response = await _http.PutAsJsonAsync($"api/me/devices/{Uri.EscapeDataString(deviceId)}", registration, Json, limit.Token);
        await EnsureSuccessAsync(response, limit.Token);
    }

    /// <summary>Waits for this device's events; null when the server needs the device to register again.</summary>
    public async Task<List<DeviceLinkEvent>?> WaitForDeviceEventsAsync(string deviceId, int waitSeconds, CancellationToken ct = default)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(waitSeconds + 20));
        using var response = await _http.GetAsync($"api/me/devices/{Uri.EscapeDataString(deviceId)}/events?wait={waitSeconds}", limit.Token);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
        await EnsureSuccessAsync(response, limit.Token);
        return await response.Content.ReadFromJsonAsync<List<DeviceLinkEvent>>(Json, limit.Token) ?? [];
    }

    /// <summary>Posts this device's result for a call another device's chat asked for.</summary>
    public async Task PostRemoteResultAsync(string deviceId, string runId, string callId, string status, string output, CancellationToken ct = default)
    {
        using var response = await _http.PostAsJsonAsync(
            $"api/me/devices/{Uri.EscapeDataString(deviceId)}/runs/{Uri.EscapeDataString(runId)}/results", new { callId, status, output }, Json, ct);
        await EnsureSuccessAsync(response, ct);
    }

    /// <summary>Asks the member, on the device they're using, to allow a call this device was asked to run.</summary>
    public async Task RequestRemoteConsentAsync(string deviceId, string runId, string callId, string action, CancellationToken ct = default)
    {
        using var response = await _http.PostAsJsonAsync(
            $"api/me/devices/{Uri.EscapeDataString(deviceId)}/runs/{Uri.EscapeDataString(runId)}/consent", new { callId, action }, Json, ct);
        await EnsureSuccessAsync(response, ct);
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
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(ReadTimeout);
        var response = await _http.GetAsync(path, limit.Token);
        await EnsureSuccessAsync(response, limit.Token);
        return (await response.Content.ReadFromJsonAsync<T>(Json, limit.Token))!;
    }

    private static HttpClient CreateHttp(string server) => new(LocalCertificatePins.CreateHandler())
    {
        BaseAddress = new Uri(server.TrimEnd('/') + "/"),
        // Conversation steps take as long as the model and tools need; quick reads set their own limit.
        Timeout = Timeout.InfiniteTimeSpan,
    };

    private static readonly TimeSpan ReadTimeout = TimeSpan.FromMinutes(2);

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



