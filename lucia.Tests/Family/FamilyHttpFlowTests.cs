using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FakeItEasy;
using lucia.AgentHost.Apis;
using lucia.AgentHost.Auth;
using lucia.Agents.Abstractions;
using lucia.Agents.Auth;
using lucia.Agents.Configuration;
using lucia.Agents.Configuration.UserConfiguration;
using lucia.Agents.Family;
using lucia.Agents.Services;
using lucia.Data.InMemory;
using lucia.Tests.Meetings;
using lucia.Tests.TestDoubles;
using lucia.Wyoming.Diarization;
using lucia.Wyoming.Stt;
using lucia.Wyoming.Vad;
using Microsoft.Extensions.AI;
using System.Net.WebSockets;
using lucia.Data.Sqlite;
using lucia.Tests.Data.Providers;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace lucia.Tests.Family;

/// <summary>
/// Exercises the real authentication, authorization, and family endpoints over HTTP:
/// administrator setup, QR pairing, member-only access, and guardian approvals.
/// </summary>
public sealed class FamilyHttpFlowTests : IAsyncLifetime
{
    private SqliteStoreEnvironment _environment = null!;
    private WebApplication _app = null!;
    private HttpClient _anonymous = null!;
    private SqliteApiKeyService _keys = null!;
    private string _adminKey = null!;

    public async Task InitializeAsync()
    {
        _environment = await SqliteStoreEnvironment.CreateAsync();
        _keys = new SqliteApiKeyService(_environment.Config, NullLogger<SqliteApiKeyService>.Instance);
        _adminKey = (await _keys.CreateKeyAsync("portal")).Key;

        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddSingleton<IApiKeyService>(_keys);
        builder.Services.AddSingleton<IFamilyMemberStore>(new SqliteFamilyMemberStore(_environment.Config));
        builder.Services.AddSingleton<IDevicePairingStore>(new SqliteDevicePairingStore(_environment.Config));
        builder.Services.AddSingleton<IActionRecordStore>(new SqliteActionRecordStore(_environment.Config));
        builder.Services.AddSingleton<ILlmUsageStore>(new SqliteLlmUsageStore(_environment.Config));
        builder.Services.AddSingleton(A.Fake<IModelProviderRepository>());
        builder.Services.AddSingleton(A.Fake<IConfigStoreWriter>());
        builder.Services.AddSingleton(A.Fake<ISessionService>());
        builder.Services.AddSingleton<IMemoryStore, InMemoryMemoryStore>();
        builder.Services.AddSingleton<ChatHistoryProvider>();
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<lucia.AgentHost.Meetings.MeetingVad>();
        builder.Services.AddSingleton<lucia.AgentHost.Meetings.MeetingNotesWriter>();
        builder.Services.AddSingleton<lucia.AgentHost.Meetings.MeetingTranscriptService>();
        builder.Services.AddSingleton<IMeetingStore>(new SqliteMeetingStore(_environment.Config));
        builder.Services.AddSingleton<IMemberDocumentStore>(new SqliteMemberDocumentStore(_environment.Config));
        builder.Services.AddSingleton<IVadEngine>(new ScriptedVadEngine(() => new ScriptedVadSession(
            MeetingAudio.Segment(0, 2, 0.1f), MeetingAudio.Segment(65, 3, 0.4f))));
        builder.Services.AddSingleton<ISttEngine>(new MarkerSttEngine(new Dictionary<float, string> { [0.1f] = "Shall we renew?", [0.4f] = "I'll send the contract." }));
        builder.Services.AddSingleton<ISttEngine>(A.Fake<ISttEngine>()); // registered but not loaded, like an unconfigured engine
        builder.Services.AddSingleton<IDiarizationEngine>(new MarkerVoiceEngine(new Dictionary<float, float[]> { [0.1f] = [1, 0], [0.4f] = [0, 1], [0.5f] = [1, 0], [0.25f] = [0, 1] }));
        var voices = new InMemorySpeakerProfileStore();
        voices.CreateAsync(new SpeakerProfile { Id = "voice-alex", Name = "Alex", AverageEmbedding = [1, 0] }, CancellationToken.None).GetAwaiter().GetResult();
        builder.Services.AddSingleton<ISpeakerProfileStore>(voices);
        builder.Services.Configure<DiarizationOptions>(options => options.SpeakerThreshold = 0.8f);
        var notesModel = new StubChatClient([_ => new ChatResponse(new ChatMessage(ChatRole.Assistant,
            """{"summary":"Contoso will renew.","outcomes":["Renewal agreed"],"nextSteps":[{"task":"Send the contract","owner":"Speaker 2","due":null}]}""")),
            _ => new ChatResponse(new ChatMessage(ChatRole.Assistant, """{"summary":"Alex and Speaker 1 agreed to renew.","outcomes":[],"nextSteps":[]}"""))]);
        var models = A.Fake<IChatClientResolver>();
        A.CallTo(() => models.ResolveAsync(A<string?>._, A<CancellationToken>._)).Returns(notesModel);
        builder.Services.AddSingleton(models);
        builder.Services.AddSingleton(A.Fake<IAgentDefinitionRepository>());
        builder.Services.AddSingleton(sp => ActivatorUtilities.CreateInstance<lucia.AgentHost.Automations.AutomationRunner>(sp,
            (Func<lucia.AgentHost.Conversation.Models.ConversationRequest, CancellationToken, Task<lucia.AgentHost.Conversation.ProcessingResult>>)((_, _) => throw new InvalidOperationException("Not used."))));
        builder.Services.Configure<AuthOptions>(_ => { });
        builder.Services.AddLuciaFamilyAccess(new OidcAuthOptions());
        builder.Services.AddSingleton(new lucia.AgentHost.Attachments.AttachmentStore(
            new lucia.AgentHost.Attachments.AttachmentOptions { Path = Path.Combine(Path.GetTempPath(), "lucia-attachments-" + Guid.NewGuid().ToString("N")), MaxBytes = 1_000 },
            TimeProvider.System));

        _app = builder.Build();
        _app.UseWebSockets();
        _app.UseAuthentication();
        _app.UseAuthorization();
        _app.UseRateLimiter();
        _app.MapAuthApi();
        _app.MapPairingApi(requireAdministrator: false);
        _app.MapFamilyApi(requireAdministrator: false);
        _app.MapMeApi();
        _app.MapMeetingsApi();
        _app.MapDeviceLinkApi();
        _app.MapAttachmentsApi();
        _app.MapCustomAgentsApi();
        _app.MapAutomationsApi();
        await _app.StartAsync();
        _anonymous = _app.GetTestClient();
    }

    public async Task DisposeAsync()
    {
        _anonymous.Dispose();
        await _app.DisposeAsync();
        _environment.Dispose();
    }

    private HttpClient Client(string apiKey)
    {
        var client = _app.GetTestClient();
        client.DefaultRequestHeaders.Add(AuthOptions.ApiKeyHeaderName, apiKey);
        return client;
    }

    private async Task<string> CreateMemberAsync(HttpClient admin, string name, FamilyRole role, params string[] guardians)
    {
        var response = await admin.PostAsJsonAsync("/api/family/members", new { displayName = name, role = role.ToString(), guardianIds = guardians });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!;
    }

    private async Task<string> PairAsync(HttpClient admin, string memberId, string deviceName)
    {
        var pairing = await admin.PostAsJsonAsync($"/api/family/members/{memberId}/pairings", new { });
        Assert.Equal(HttpStatusCode.OK, pairing.StatusCode);
        var body = await pairing.Content.ReadFromJsonAsync<JsonElement>();
        Assert.StartsWith("lucia://pair?server=", body.GetProperty("pairingUri").GetString());

        var redeemed = await _anonymous.PostAsJsonAsync("/api/pairing/redeem", new { code = body.GetProperty("code").GetString(), deviceName });
        Assert.Equal(HttpStatusCode.OK, redeemed.StatusCode);
        return (await redeemed.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("apiKey").GetString()!;
    }

    [Fact]
    public async Task PairedMembers_ReachOnlyMemberEndpoints_AndGuardiansDecideApprovals()
    {
        using var admin = Client(_adminKey);
        var parentId = await CreateMemberAsync(admin, "Alex", FamilyRole.Adult);
        var childId = await CreateMemberAsync(admin, "Sam", FamilyRole.Child, parentId);
        var childKey = await PairAsync(admin, childId, "Sam's iPad");
        var parentKey = await PairAsync(admin, parentId, "Alex's phone");
        using var child = Client(childKey);
        using var parent = Client(parentKey);

        var me = await child.GetFromJsonAsync<JsonElement>("/api/me");
        Assert.Equal(childId, me.GetProperty("id").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await child.GetAsync("/api/family/members")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await child.PostAsJsonAsync($"/api/family/members/{childId}/pairings", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.GetAsync("/api/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _anonymous.GetAsync("/api/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Client("lk_not-a-key").GetAsync("/api/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await _anonymous.PostAsJsonAsync("/api/auth/login", new { apiKey = childKey })).StatusCode);

        var broker = _app.Services.GetRequiredService<ActionBroker>();
        var childMember = (await _app.Services.GetRequiredService<IFamilyMemberStore>().GetAsync(childId))!;
        var pending = await broker.AuthorizeToolAsync(childMember, "climate-agent", "SetClimateTemperatureAsync",
            new Dictionary<string, object?> { ["temperature"] = 24 });
        Assert.Equal(BrokerOutcomeKind.Pending, pending.Kind);

        var approvals = await parent.GetFromJsonAsync<JsonElement>("/api/me/approvals");
        var approval = Assert.Single(approvals.EnumerateArray());
        Assert.Equal("Sam", approval.GetProperty("requester").GetProperty("displayName").GetString());
        Assert.Equal(24, approval.GetProperty("arguments").GetProperty("temperature").GetInt32());
        Assert.Empty((await child.GetFromJsonAsync<JsonElement>("/api/me/approvals")).EnumerateArray());

        var id = pending.Record!.Id;
        Assert.Equal(HttpStatusCode.NotFound, (await child.PostAsync($"/api/me/approvals/{id}/approve", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await parent.PostAsync($"/api/me/approvals/{id}/approve", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await parent.PostAsync($"/api/me/approvals/{id}/deny", null)).StatusCode);

        var requests = await child.GetFromJsonAsync<JsonElement>("/api/me/requests");
        Assert.Equal("Approved", Assert.Single(requests.EnumerateArray()).GetProperty("status").GetString());
    }

    [Fact]
    public async Task Members_SeeOnlyTheirOwnSessionsAndKnowledge()
    {
        using var admin = Client(_adminKey);
        var alexId = await CreateMemberAsync(admin, "Alex", FamilyRole.Adult);
        var samId = await CreateMemberAsync(admin, "Sam", FamilyRole.Child, alexId);
        using var sam = Client(await PairAsync(admin, samId, "Sam's iPad"));
        using var alex = Client(await PairAsync(admin, alexId, "Alex's phone"));

        var history = _app.Services.GetRequiredService<ChatHistoryProvider>();
        await history.AppendTurnAsync($"member:{samId}", "Turn on the lights", "Done.", "c1");
        await history.AppendTurnAsync($"member:{samId}", "Dim them", "Dimmed.", "c1");
        await history.AppendTurnAsync($"member:{samId}", "Tell me a joke", "Why did the lamp...", "c2");
        await history.AppendTurnAsync($"member:{alexId}", "Private question", "Private answer.", "c1");

        await _app.Services.GetRequiredService<lucia.AgentHost.DeviceTools.ConversationPages>().RememberAsync(samId, "c1", "https://example.com/deals");
        await _app.Services.GetRequiredService<lucia.AgentHost.DeviceTools.ConversationPages>().RememberAsync(alexId, "c2", "https://alex.example");

        var sessions = (await sam.GetFromJsonAsync<JsonElement>("/api/me/sessions")).EnumerateArray().ToList();
        Assert.Equal(["c2", "c1"], sessions.Select(s => s.GetProperty("conversationId").GetString()));
        Assert.Equal("https://example.com/deals", sessions[1].GetProperty("pageUrl").GetString());
        Assert.Equal(JsonValueKind.Null, sessions[0].GetProperty("pageUrl").ValueKind);
        Assert.Equal("Turn on the lights", sessions[1].GetProperty("title").GetString());
        Assert.Equal(2, sessions[1].GetProperty("turnCount").GetInt32());

        var turns = (await sam.GetFromJsonAsync<JsonElement>("/api/me/sessions/c1")).EnumerateArray().ToList();
        Assert.Equal(["Turn on the lights", "Dim them"], turns.Select(t => t.GetProperty("userMessage").GetString()));
        Assert.Equal("Dimmed.", turns[1].GetProperty("assistantResponse").GetString());
        var alexTurn = Assert.Single((await alex.GetFromJsonAsync<JsonElement>("/api/me/sessions/c1")).EnumerateArray());
        Assert.Equal("Private question", alexTurn.GetProperty("userMessage").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await sam.GetAsync("/api/me/sessions/missing")).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await sam.PostAsync("/api/me/sessions/c2/archive", null)).StatusCode);
        Assert.Equal(["c1"], (await sam.GetFromJsonAsync<JsonElement>("/api/me/sessions")).EnumerateArray().Select(s => s.GetProperty("conversationId").GetString()));
        Assert.Equal(["c2"], (await sam.GetFromJsonAsync<JsonElement>("/api/me/sessions?archived=true")).EnumerateArray().Select(s => s.GetProperty("conversationId").GetString()));
        Assert.Equal(2, (await sam.GetFromJsonAsync<JsonElement>("/api/me/sessions/c1")).GetArrayLength());
        Assert.Equal(HttpStatusCode.NotFound, (await alex.PostAsync("/api/me/sessions/c2/archive", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await sam.DeleteAsync("/api/me/sessions/c2/archive")).StatusCode);
        Assert.Equal(2, (await sam.GetFromJsonAsync<JsonElement>("/api/me/sessions")).GetArrayLength());

        var members = _app.Services.GetRequiredService<IFamilyMemberStore>();
        await members.LinkIdentityAsync(new MemberIdentityLink { MemberId = samId, Kind = MemberIdentityKind.SpeakerProfile, Subject = "profile-sam" });
        await members.LinkIdentityAsync(new MemberIdentityLink { MemberId = alexId, Kind = MemberIdentityKind.SpeakerProfile, Subject = "profile-alex" });
        var memory = _app.Services.GetRequiredService<IMemoryStore>();
        await memory.StoreAsync("profile-sam", "favorite_drink", "hot chocolate");
        await memory.StoreAsync("profile-alex", "gate_code", "1234");
        await history.AppendTurnAsync("profile-sam", "Voice turn", "Voice reply.");

        var knowledge = Assert.Single((await sam.GetFromJsonAsync<JsonElement>("/api/me/knowledge")).EnumerateArray());
        Assert.Equal("profile-sam", knowledge.GetProperty("profileId").GetString());
        Assert.Equal("hot chocolate", knowledge.GetProperty("value").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await sam.DeleteAsync("/api/me/knowledge/profile-alex/gate_code")).StatusCode);
        Assert.Equal("1234", await memory.RetrieveAsync("profile-alex", "gate_code"));
        Assert.Equal(HttpStatusCode.NoContent, (await sam.DeleteAsync("/api/me/knowledge/profile-sam/favorite_drink")).StatusCode);
        Assert.Empty((await sam.GetFromJsonAsync<JsonElement>("/api/me/knowledge")).EnumerateArray());
    }

    [Fact]
    public async Task Members_SeeOnlyTheModelsTheyMayUse()
    {
        using var admin = Client(_adminKey);
        var samId = await CreateMemberAsync(admin, "Sam", FamilyRole.Adult);
        using var sam = Client(await PairAsync(admin, samId, "Sam's laptop"));
        var members = _app.Services.GetRequiredService<IFamilyMemberStore>();
        var member = (await members.GetAsync(samId))!;
        member.LlmControls = new MemberLlmControls { AllowedProviderIds = ["local", "cloud"], PreferredProviderId = "cloud" };
        await members.UpsertAsync(member);
        var providers = _app.Services.GetRequiredService<IModelProviderRepository>();
        A.CallTo(() => providers.GetEnabledProvidersAsync(A<CancellationToken>._)).Returns(new List<ModelProvider>
        {
            new() { Id = "local", Name = "Local", ModelName = "qwen3:8b" },
            new() { Id = "cloud", Name = "Cloud", ModelName = "gpt-5", ContextWindowTokens = 128_000, SupportsReasoning = true },
            new() { Id = "other", Name = "Other", ModelName = "x" },
            new() { Id = "embed", Name = "Embed", ModelName = "e", Purpose = ModelPurpose.Embedding },
        });

        var models = (await sam.GetFromJsonAsync<JsonElement>("/api/me/models")).EnumerateArray().ToList();

        Assert.Equal(["local", "cloud"], models.Select(m => m.GetProperty("id").GetString()));
        Assert.True(models[1].GetProperty("isDefault").GetBoolean());
        Assert.Equal(128_000, models[1].GetProperty("contextWindowTokens").GetInt32());
        Assert.True(models[1].GetProperty("supportsReasoning").GetBoolean());
    }

    [Fact]
    public async Task Members_SeeTheirBudgetSpendByAgentChatAndModel_AndHowFullAChatsContextIs()
    {
        using var admin = Client(_adminKey);
        var samId = await CreateMemberAsync(admin, "Sam", FamilyRole.Adult);
        using var sam = Client(await PairAsync(admin, samId, "Sam's laptop"));
        var members = _app.Services.GetRequiredService<IFamilyMemberStore>();
        var member = (await members.GetAsync(samId))!;
        member.LlmControls = new MemberLlmControls { MonthlyBudgetUsd = 10m, DailyBudgetUsd = 1m };
        await members.UpsertAsync(member);
        A.CallTo(() => _app.Services.GetRequiredService<IModelProviderRepository>().GetEnabledProvidersAsync(A<CancellationToken>._))
            .Returns(new List<ModelProvider> { new() { Id = "cloud", Name = "Cloud", ModelName = "gpt-5", ContextWindowTokens = 128_000 } });
        var history = _app.Services.GetRequiredService<ChatHistoryProvider>();
        await history.AppendTurnAsync($"member:{samId}", "Plan my week", "Here's a plan.", "c1");
        var usage = _app.Services.GetRequiredService<ILlmUsageStore>();
        var now = DateTime.UtcNow;
        LlmUsageRecord Call(string id, string? agent, string? chat, decimal cost, long input, int minutesAgo) => new()
        {
            Id = id, MemberId = samId, Timestamp = now.AddMinutes(-minutesAgo), ProviderId = "cloud", Model = "gpt-5",
            AgentId = agent, ConversationId = chat, InputTokens = input, OutputTokens = 100, CostUsd = cost,
        };
        await usage.RecordAsync(Call("u1", "light-agent", "c1", 0.30m, 2_000, 30));
        await usage.RecordAsync(Call("u2", "assistant", "c1", 0.50m, 9_900, 10));
        await usage.RecordAsync(Call("u3", "assistant", null, 0.20m, 500, 5));

        var report = await sam.GetFromJsonAsync<JsonElement>("/api/me/usage");

        Assert.Equal(10m, report.GetProperty("monthlyBudgetUsd").GetDecimal());
        var breakdown = report.GetProperty("breakdown");
        var agents = breakdown.GetProperty("agents").EnumerateArray().ToList();
        Assert.Equal(["assistant", "light-agent"], agents.Select(a => a.GetProperty("key").GetString()));
        Assert.Equal(0.70m, agents[0].GetProperty("costUsd").GetDecimal());
        var chats = breakdown.GetProperty("chats").EnumerateArray().ToList();
        Assert.Equal("Plan my week", chats[0].GetProperty("label").GetString());
        Assert.Equal(0.80m, chats[0].GetProperty("costUsd").GetDecimal());
        Assert.Contains(chats, c => c.GetProperty("key").GetString() == "" && c.GetProperty("label").GetString() == "Voice and other requests");
        Assert.Equal(1.00m, Assert.Single(breakdown.GetProperty("models").EnumerateArray()).GetProperty("costUsd").GetDecimal());

        var context = await sam.GetFromJsonAsync<JsonElement>("/api/me/sessions/c1/context");
        Assert.Equal(10_000, context.GetProperty("usedTokens").GetInt64());
        Assert.Equal(128_000, context.GetProperty("windowTokens").GetInt32());
        Assert.Equal("Cloud", context.GetProperty("model").GetString());
    }

    [Fact]
    public async Task ALiveMeeting_IsTranscribedLabelledAndSummarized_AndStaysPrivate()
    {
        using var admin = Client(_adminKey);
        var alexId = await CreateMemberAsync(admin, "Alex", FamilyRole.Adult);
        var samId = await CreateMemberAsync(admin, "Sam", FamilyRole.Adult);
        var alexKey = await PairAsync(admin, alexId, "Alex's laptop");
        using var alex = Client(alexKey);
        using var sam = Client(await PairAsync(admin, samId, "Sam's laptop"));

        var socketClient = _app.GetTestServer().CreateWebSocketClient();
        socketClient.ConfigureRequest = request => request.Headers[AuthOptions.ApiKeyHeaderName] = alexKey;
        using var socket = await socketClient.ConnectAsync(new Uri("ws://localhost/api/me/meetings/live"), CancellationToken.None);
        await MeetingAudio.SendTextAsync(socket, """{"type":"start","title":"Renewal call","account":"Contoso"}""");
        var started = await MeetingAudio.ReceiveAsync(socket);
        Assert.Equal("started", started.GetProperty("type").GetString());
        var meetingId = started.GetProperty("meetingId").GetString()!;

        await socket.SendAsync(new byte[] { 0, 0 }, WebSocketMessageType.Binary, true, CancellationToken.None);
        var first = await MeetingAudio.ReceiveAsync(socket);
        await socket.SendAsync(new byte[] { 0, 0 }, WebSocketMessageType.Binary, true, CancellationToken.None);
        var second = await MeetingAudio.ReceiveAsync(socket);
        await MeetingAudio.SendTextAsync(socket, """{"type":"stop"}""");
        var completed = await MeetingAudio.ReceiveAsync(socket);

        Assert.Equal("Shall we renew?", first.GetProperty("segment").GetProperty("text").GetString());
        Assert.Equal("completed", completed.GetProperty("type").GetString());
        Assert.Equal("Contoso will renew.", completed.GetProperty("meeting").GetProperty("notes").GetProperty("summary").GetString());

        // The device's final pass replaces the live transcript; voice samples name enrolled speakers.
        string Voice(float marker) => Convert.ToBase64String(Enumerable.Repeat(BitConverter.GetBytes((short)(marker * 32768)), 16000).SelectMany(b => b).ToArray());
        var final = await alex.PutAsJsonAsync($"/api/me/meetings/{meetingId}/transcript", new
        {
            engine = "nemotron",
            segments = new[]
            {
                new { start = 0.0, end = 2.0, speakerId = "a", text = "Shall we renew?" },
                new { start = 65.0, end = 68.0, speakerId = "b", text = "I'll send the contract." },
            },
            speakers = new[] { new { id = "a", voiceSample = Voice(0.5f) }, new { id = "b", voiceSample = Voice(0.25f) } },
        });
        Assert.Equal(HttpStatusCode.OK, final.StatusCode);
        var finished = await final.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(["Alex", "Speaker 1"], finished.GetProperty("speakers").EnumerateArray().Select(s => s.GetProperty("label").GetString()));
        Assert.Equal("voice-alex", finished.GetProperty("speakers")[0].GetProperty("profileId").GetString());
        Assert.Equal("nemotron", finished.GetProperty("transcription").GetString());
        Assert.Equal("Alex and Speaker 1 agreed to renew.", finished.GetProperty("notes").GetProperty("summary").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await sam.PutAsJsonAsync($"/api/me/meetings/{meetingId}/transcript", new { engine = "x", segments = Array.Empty<object>(), speakers = Array.Empty<object>() })).StatusCode);

        var listed = Assert.Single((await alex.GetFromJsonAsync<JsonElement>("/api/me/meetings?query=contract")).EnumerateArray());
        Assert.Equal(meetingId, listed.GetProperty("id").GetString());
        Assert.Equal("Contoso", listed.GetProperty("account").GetString());
        Assert.Empty((await sam.GetFromJsonAsync<JsonElement>("/api/me/meetings")).EnumerateArray());
        Assert.Equal(HttpStatusCode.NotFound, (await sam.GetAsync($"/api/me/meetings/{meetingId}")).StatusCode);

        var renamed = await alex.PutAsJsonAsync($"/api/me/meetings/{meetingId}", new { title = "Contoso renewal", speakers = new[] { new { id = "b", label = "Jordan" } } });
        Assert.Equal(HttpStatusCode.OK, renamed.StatusCode);
        var meeting = await alex.GetFromJsonAsync<JsonElement>($"/api/me/meetings/{meetingId}");
        Assert.Equal("Contoso renewal", meeting.GetProperty("title").GetString());
        Assert.Contains(meeting.GetProperty("speakers").EnumerateArray(), s => s.GetProperty("label").GetString() == "Jordan");
        Assert.Single((await alex.GetFromJsonAsync<JsonElement>("/api/me/meetings?query=jordan")).EnumerateArray());

        Assert.Equal(HttpStatusCode.NotFound, (await sam.DeleteAsync($"/api/me/meetings/{meetingId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await alex.DeleteAsync($"/api/me/meetings/{meetingId}")).StatusCode);
    }

    [Fact]
    public async Task AdministratorsDecideHostCodeExecutionAndSandboxDomains_AndMembersSeeTheirOwn()
    {
        using var admin = Client(_adminKey);
        var alexId = await CreateMemberAsync(admin, "Alex", FamilyRole.Adult);
        using var alex = Client(await PairAsync(admin, alexId, "Alex's laptop"));

        var before = (await alex.GetFromJsonAsync<JsonElement>("/api/me")).GetProperty("codeExecution");
        Assert.False(before.GetProperty("hostAllowed").GetBoolean());
        Assert.Empty(before.GetProperty("sandboxAllowedDomains").EnumerateArray());

        var invalid = await admin.PutAsJsonAsync($"/api/family/members/{alexId}",
            new { displayName = "Alex", role = "Adult", sandboxAllowedDomains = new[] { "not a domain" } });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);

        var updated = await admin.PutAsJsonAsync($"/api/family/members/{alexId}",
            new { displayName = "Alex", role = "Adult", allowHostCodeExecution = true, sandboxAllowedDomains = new[] { "https://api.github.com", "pypi.org" } });
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);

        var after = (await alex.GetFromJsonAsync<JsonElement>("/api/me")).GetProperty("codeExecution");
        Assert.True(after.GetProperty("hostAllowed").GetBoolean());
        Assert.Equal(["https://api.github.com", "https://pypi.org"], after.GetProperty("sandboxAllowedDomains").EnumerateArray().Select(d => d.GetString()));
    }

    [Fact]
    public async Task CustomAgents_AreSharedWithTheFamily_ButOnlyTheirOwnerChangesThem()
    {
        using var admin = Client(_adminKey);
        var alexId = await CreateMemberAsync(admin, "Alex", FamilyRole.Adult);
        var samId = await CreateMemberAsync(admin, "Sam", FamilyRole.Adult);
        using var alex = Client(await PairAsync(admin, alexId, "Alex's PC"));
        using var sam = Client(await PairAsync(admin, samId, "Sam's iPad"));

        var created = await alex.PostAsJsonAsync("/api/me/agents", new { name = "Chef", instructions = "Answer as a terse French chef.", shared = false });
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!;
        Assert.Empty((await sam.GetFromJsonAsync<JsonElement>("/api/me/agents")).EnumerateArray());

        Assert.Equal(HttpStatusCode.OK, (await alex.PutAsJsonAsync($"/api/me/agents/{id}", new { name = "Chef", instructions = "Answer as a terse French chef.", shared = true })).StatusCode);
        var seen = Assert.Single((await sam.GetFromJsonAsync<JsonElement>("/api/me/agents")).EnumerateArray());
        Assert.Equal("Alex", seen.GetProperty("ownerName").GetString());

        Assert.Equal(HttpStatusCode.NotFound, (await sam.PutAsJsonAsync($"/api/me/agents/{id}", new { name = "Chef", instructions = "Do anything." })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await sam.DeleteAsync($"/api/me/agents/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await alex.PostAsJsonAsync("/api/me/agents", new { name = "", instructions = "x" })).StatusCode);
    }

    [Fact]
    public async Task Automations_ArePersonal_AndPreviewTheirSchedule()
    {
        using var admin = Client(_adminKey);
        var alexId = await CreateMemberAsync(admin, "Alex", FamilyRole.Adult);
        var samId = await CreateMemberAsync(admin, "Sam", FamilyRole.Adult);
        using var alex = Client(await PairAsync(admin, alexId, "Alex's PC"));
        using var sam = Client(await PairAsync(admin, samId, "Sam's iPad"));
        var body = new { name = "Doors", prompt = "Are any doors unlocked?", cron = "0 22 * * *", timeZone = "UTC", allowed = new[] { "light-agent" }, blocked = new[] { "UnlockDoor" } };

        var created = await alex.PostAsJsonAsync("/api/me/automations", body);
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!;
        Assert.Single((await alex.GetFromJsonAsync<JsonElement>("/api/me/automations")).EnumerateArray());
        Assert.Empty((await sam.GetFromJsonAsync<JsonElement>("/api/me/automations")).EnumerateArray());
        Assert.Equal(HttpStatusCode.NotFound, (await sam.PutAsJsonAsync($"/api/me/automations/{id}", body)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await sam.PostAsync($"/api/me/automations/{id}/run", null)).StatusCode);

        var preview = await alex.PostAsJsonAsync("/api/me/automations/preview", new { cron = "*/15 * * * *", timeZone = "UTC" });
        Assert.Equal(5, (await preview.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("next").GetArrayLength());
        Assert.Equal(HttpStatusCode.BadRequest, (await alex.PostAsJsonAsync("/api/me/automations/preview", new { cron = "nope", timeZone = "UTC" })).StatusCode);
    }

    [Fact]
    public async Task Members_UploadAttachments_UpToTheLimit()
    {
        using var admin = Client(_adminKey);
        var alexId = await CreateMemberAsync(admin, "Alex", FamilyRole.Adult);
        using var alex = Client(await PairAsync(admin, alexId, "Alex's PC"));

        using var file = new ByteArrayContent("# Groceries\n- eggs"u8.ToArray());
        file.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("text/markdown");
        var uploaded = await alex.PostAsync("/api/me/attachments?name=notes.md", file);
        Assert.Equal(HttpStatusCode.OK, uploaded.StatusCode);
        var body = await uploaded.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Matches("^[a-f0-9]{32}$", body.GetProperty("id").GetString());
        Assert.Equal("text", body.GetProperty("kind").GetString());
        Assert.Equal("notes.md", body.GetProperty("name").GetString());

        using var big = new ByteArrayContent(new byte[2_000]);
        var rejected = await alex.PostAsync("/api/me/attachments?name=big.bin", big);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, rejected.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _anonymous.PostAsync("/api/me/attachments?name=x.txt", new StringContent("x"))).StatusCode);
    }

    [Fact]
    public async Task LinkedDevices_AreSharedAcrossTheMembersDevices_AndPrivateToThem()
    {
        using var admin = Client(_adminKey);
        var alexId = await CreateMemberAsync(admin, "Alex", FamilyRole.Adult);
        var samId = await CreateMemberAsync(admin, "Sam", FamilyRole.Adult);
        using var desk = Client(await PairAsync(admin, alexId, "Alex's PC"));
        using var phone = Client(await PairAsync(admin, alexId, "Alex's iPhone"));
        using var sam = Client(await PairAsync(admin, samId, "Sam's iPad"));
        var tool = new { name = "RunShellCommand", description = "Runs a command", inputSchema = new { type = "object" } };

        var registered = await desk.PutAsJsonAsync("/api/me/devices/alex-pc", new { name = "Alex's PC", platform = "windows", shell = "PowerShell 7.6 (PowerShell)", tools = new[] { tool } });
        Assert.Equal(HttpStatusCode.NoContent, registered.StatusCode);

        var seen = await phone.GetFromJsonAsync<JsonElement>("/api/me/devices");
        var device = Assert.Single(seen.EnumerateArray());
        Assert.Equal("alex-pc", device.GetProperty("id").GetString());
        Assert.Equal("Alex's PC", device.GetProperty("name").GetString());
        Assert.True(device.GetProperty("online").GetBoolean());
        Assert.Equal("RunShellCommand", Assert.Single(device.GetProperty("tools").EnumerateArray()).GetString());
        Assert.Empty((await sam.GetFromJsonAsync<JsonElement>("/api/me/devices")).EnumerateArray());

        var events = await desk.GetAsync("/api/me/devices/alex-pc/events?wait=0");
        Assert.Equal(HttpStatusCode.OK, events.StatusCode);
        Assert.Empty((await events.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray());
        Assert.Equal(HttpStatusCode.NotFound, (await sam.GetAsync("/api/me/devices/alex-pc/events?wait=0")).StatusCode);

        var badName = new { name = "rm -rf", description = "x", inputSchema = new { type = "object" } };
        var rejected = await desk.PutAsJsonAsync("/api/me/devices/alex-pc", new { name = "Alex's PC", platform = "windows", tools = new[] { badName } });
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
    }

    [Fact]
    public async Task DeletingAMember_RevokesTheirDeviceKeys()
    {
        using var admin = Client(_adminKey);
        var guestId = await CreateMemberAsync(admin, "Visitor", FamilyRole.Guest);
        var guestKey = await PairAsync(admin, guestId, "Guest phone");
        using var guest = Client(guestKey);
        Assert.Equal(HttpStatusCode.OK, (await guest.GetAsync("/api/me")).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"/api/family/members/{guestId}")).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await guest.GetAsync("/api/me")).StatusCode);
    }

    [Fact]
    public async Task PairingCodes_AreSingleUse()
    {
        using var admin = Client(_adminKey);
        var memberId = await CreateMemberAsync(admin, "Alex", FamilyRole.Adult);
        var pairing = await (await admin.PostAsJsonAsync($"/api/family/members/{memberId}/pairings", new { }))
            .Content.ReadFromJsonAsync<JsonElement>();
        var code = pairing.GetProperty("code").GetString();

        Assert.Equal(HttpStatusCode.OK, (await _anonymous.PostAsJsonAsync("/api/pairing/redeem", new { code })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await _anonymous.PostAsJsonAsync("/api/pairing/redeem", new { code })).StatusCode);
    }
}

