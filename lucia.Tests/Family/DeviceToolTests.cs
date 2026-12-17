using System.Text.Json;
using lucia.Agents.Family;
using lucia.Agents.Harness;
using lucia.Data.Sqlite;
using lucia.Tests.Data.Providers;
using lucia.Tests.TestDoubles;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;

namespace lucia.Tests.Family;

/// <summary>
/// Device tools run on the member's own computer: the harness parks the call, the app runs it
/// and posts the result. The broker decides first, so blocked calls never reach the device.
/// </summary>
public sealed class DeviceToolTests : IDisposable
{
    private static readonly JsonElement ClickSchema = JsonDocument.Parse("""
        {"type":"object","properties":{"windowId":{"type":"string"},"element":{"type":"integer"}},"required":["windowId","element"]}
        """).RootElement.Clone();

    private readonly SqliteStoreEnvironment _environment;
    private readonly SqliteActionRecordStore _actions;
    private readonly ActionBroker _broker;
    private readonly FamilyMember _adult = new() { Id = "alex", DisplayName = "Alex", Role = FamilyRole.Adult };
    private readonly FamilyMember _child = new() { Id = "sam", DisplayName = "Sam", Role = FamilyRole.Child, GuardianIds = ["alex"] };

    public DeviceToolTests()
    {
        _environment = SqliteStoreEnvironment.CreateAsync().GetAwaiter().GetResult();
        _actions = new SqliteActionRecordStore(_environment.Config);
        var members = new SqliteFamilyMemberStore(_environment.Config);
        members.UpsertAsync(_adult).GetAwaiter().GetResult();
        members.UpsertAsync(_child).GetAwaiter().GetResult();
        _broker = new ActionBroker(_actions, members, TimeProvider.System, NullLogger<ActionBroker>.Instance);
    }

    public void Dispose() => _environment.Dispose();

    private static DeviceToolDeclaration Tool(string name) => new(name, $"{name} on this computer.", ClickSchema);

    private static Func<StubChatClient.InvocationContext, ChatResponse> Call(string function) =>
        _ => new ChatResponse(new ChatMessage(ChatRole.Assistant, [
            new FunctionCallContent("call-1", function, new Dictionary<string, object?> { ["windowId"] = "w1", ["element"] = 4 }),
        ]));

    // The model's final answer repeats what the tool returned, so the test can see it.
    private static ChatResponse EchoToolResult(StubChatClient.InvocationContext context) =>
        new(new ChatMessage(ChatRole.Assistant, string.Join(" | ",
            context.Messages.SelectMany(m => m.Contents).OfType<FunctionResultContent>().Select(r => r.Result?.ToString()))));

    private async Task<(Task<AgentResponse> Response, DeviceRun Run)> StartAsync(FamilyMember member, string toolName, StubChatClient coordinator)
    {
        var run = new DeviceRun(member.Id, "alex-pc", [Tool(toolName)]);
        var harness = AssistantHarnessFactory.Create(
            coordinator, [], [], NullLoggerFactory.Instance, [.. run.Tools.Select(t => new DeviceToolFunction(t))]);
        Task<AgentResponse> response;
        using (MemberActionScope.Begin(member, _broker))
        using (DeviceRunScope.Begin(run))
        {
            response = Task.Run(() => harness.RunAsync("save my document"));
        }
        await Task.Yield();
        return (response, run);
    }

    [Fact]
    public async Task AdultCall_ParksForTheDevice_ResumesWithItsResult_AndIsAudited()
    {
        using var coordinator = new StubChatClient([Call("ClickElement"), EchoToolResult]);
        var (response, run) = await StartAsync(_adult, "ClickElement", coordinator);

        var call = (await run.NextPromptAsync(CancellationToken.None).AsTask().WaitAsync(TimeSpan.FromSeconds(10))).Call;
        Assert.Equal("ClickElement", call.Name);
        Assert.Equal(4, call.Arguments.GetProperty("element").GetInt32());
        Assert.True(run.TryComplete(call.CallId, DeviceToolResult.Ok("Clicked Save in Untitled - Notepad.")));

        Assert.Contains("Clicked Save", (await response.WaitAsync(TimeSpan.FromSeconds(10))).Text);
        var audit = Assert.Single(await _actions.ListForRequesterAsync(_adult.Id, 10));
        Assert.Equal(ActionStatus.Succeeded, audit.Status);
        Assert.Equal(RolePresets.DeviceAgentId, audit.AgentId);
        Assert.Equal("ClickElement", audit.CapabilityId);
    }

    [Fact]
    public async Task AnOpenedPage_IsReportedWithItsChat_SoOtherDevicesCanReopenIt()
    {
        (string Conversation, string Url)? opened = null;
        var run = new DeviceRun(_adult.Id, "alex-pc", [Tool("OpenWebPage")]) { PageOpened = (conversation, url) => opened = (conversation, url) };
        using var coordinator = new StubChatClient([
            _ => new ChatResponse(new ChatMessage(ChatRole.Assistant, [
                new FunctionCallContent("call-1", "OpenWebPage", new Dictionary<string, object?> { ["url"] = "https://example.com/deals" }),
            ])),
            EchoToolResult,
        ]);
        var harness = AssistantHarnessFactory.Create(coordinator, [], [], NullLoggerFactory.Instance, [new DeviceToolFunction(Tool("OpenWebPage"))]);
        Task<AgentResponse> response;
        using (MemberActionScope.Begin(_adult, _broker, conversationId: "chat-1"))
        using (DeviceRunScope.Begin(run))
        {
            response = Task.Run(() => harness.RunAsync("open the deals page"));
        }

        var call = (await run.NextPromptAsync(CancellationToken.None).AsTask().WaitAsync(TimeSpan.FromSeconds(10))).Call;
        run.TryComplete(call.CallId, DeviceToolResult.Ok("Opened Deals."));
        await response.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(("chat-1", "https://example.com/deals"), opened);
    }

    [Fact]
    public async Task AToolCallTheModelWroteAsText_StillReachesTheDevice()
    {
        const string Leaked = "Let me check HND too.<tool_call>\n<function=OpenWebPage>\n<parameter=url>\nhttps://www.google.com/travel/flights?q=CLT%20to%20HND\n</parameter>\n</function>\n</tool_call>";
        var run = new DeviceRun(_adult.Id, "alex-pc", [Tool("OpenWebPage")]);
        using var model = new StubChatClient([_ => new ChatResponse(new ChatMessage(ChatRole.Assistant, Leaked)), EchoToolResult]);
        using var coordinator = new lucia.Agents.Providers.LeakedToolCallChatClient(model);
        var harness = AssistantHarnessFactory.Create(coordinator, [], [], NullLoggerFactory.Instance, [new DeviceToolFunction(Tool("OpenWebPage"))]);
        Task<AgentResponse> response;
        using (MemberActionScope.Begin(_adult, _broker))
        using (DeviceRunScope.Begin(run))
        {
            response = Task.Run(() => harness.RunAsync("check the fares"));
        }

        var call = (await run.NextPromptAsync(CancellationToken.None).AsTask().WaitAsync(TimeSpan.FromSeconds(10))).Call;
        Assert.Equal("https://www.google.com/travel/flights?q=CLT%20to%20HND", call.Arguments.GetProperty("url").GetString());
        run.TryComplete(call.CallId, DeviceToolResult.Ok("Opened Google Flights."));
        Assert.DoesNotContain("<tool_call>", (await response.WaitAsync(TimeSpan.FromSeconds(10))).Text);
    }

    [Fact]
    public async Task ARunKeepsCallingTools_UntilTheModelAnswers()
    {
        const int Rounds = 40;
        using var model = new StubChatClient(Enumerable.Range(0, Rounds + 1).Select(i => (Func<StubChatClient.InvocationContext, ChatResponse>)(_ => i < Rounds
            ? new ChatResponse(new ChatMessage(ChatRole.Assistant, [new FunctionCallContent($"call-{i}", "Ping")]))
            : new ChatResponse(new ChatMessage(ChatRole.Assistant, "Done.")))));
        var ping = AIFunctionFactory.Create(() => "pong", "Ping");
        var harness = AssistantHarnessFactory.Create(model, [], [], NullLoggerFactory.Instance, serverTools: [ping]);

        var response = await harness.RunAsync("keep going");

        Assert.Equal(Rounds + 1, model.InvocationCount);
        Assert.Equal("Done.", response.Text);
    }

    [Fact]
    public async Task ACallLeftWaiting_HibernatesTheRun_ThenTheRebuiltRunCarriesOnWithItsRealResult()
    {
        using var model = new StubChatClient([Call("ClickElement"), EchoToolResult]);
        var harness = AssistantHarnessFactory.Create(model, [], [], NullLoggerFactory.Instance, [new DeviceToolFunction(Tool("ClickElement"))]);
        var first = new DeviceRun(_adult.Id, "alex-pc", [Tool("ClickElement")]) { HibernateAfter = TimeSpan.FromMilliseconds(50) };
        using (MemberActionScope.Begin(_adult, _broker))
        using (DeviceRunScope.Begin(first))
        {
            await HarnessContinuation.RunAsync(harness, new ChatMessage(ChatRole.User, "click it"), CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));
        }

        var parked = first.Hibernated!;
        Assert.Equal(1, model.InvocationCount);
        Assert.NotNull(parked.RecordId);
        var saved = JsonSerializer.SerializeToElement(first.SavedMessages, AIJsonUtilities.DefaultOptions)
            .Deserialize<List<ChatMessage>>(AIJsonUtilities.DefaultOptions)!;
        Assert.Contains(saved.SelectMany(m => m.Contents).OfType<FunctionCallContent>(), c => c.CallId == parked.ModelCallId);

        var restored = new DeviceToolCall(parked.Name, parked.Arguments, parked.CallId) { DeviceId = parked.DeviceId, RecordId = parked.RecordId, ModelCallId = parked.ModelCallId };
        var second = new DeviceRun(_adult.Id, "alex-pc", [Tool("ClickElement")]) { Id = first.Id, Resuming = restored, SavedMessages = saved };
        second.Restore(restored);
        Assert.True(second.TryComplete(parked.CallId, DeviceToolResult.Ok("Clicked.")));
        AgentResponse resumed;
        using (MemberActionScope.Begin(_adult, _broker))
        using (DeviceRunScope.Begin(second))
        {
            resumed = await HarnessContinuation.RunAsync(harness, new ChatMessage(ChatRole.User, "ignored"), CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));
        }

        Assert.Equal("Clicked.", resumed.Text);
        Assert.Equal(ActionStatus.Succeeded, (await _actions.GetAsync(parked.RecordId!))!.Status);
    }

    [Fact]
    public async Task ChildCall_IsRefusedBeforeReachingTheDevice()
    {
        using var coordinator = new StubChatClient([Call("ClickElement"), EchoToolResult]);
        var (response, run) = await StartAsync(_child, "ClickElement", coordinator);

        Assert.Contains("not allowed", (await response.WaitAsync(TimeSpan.FromSeconds(10))).Text);
        Assert.False(run.HasPendingCall);
    }

    [Fact]
    public async Task MemberDeclining_TellsTheModelNotToTryAnotherWay()
    {
        using var coordinator = new StubChatClient([Call("ClickElement"), EchoToolResult]);
        var (response, run) = await StartAsync(_adult, "ClickElement", coordinator);

        var call = (await run.NextPromptAsync(CancellationToken.None).AsTask().WaitAsync(TimeSpan.FromSeconds(10))).Call;
        run.TryComplete(call.CallId, DeviceToolResult.Declined());

        Assert.Contains("declined", (await response.WaitAsync(TimeSpan.FromSeconds(10))).Text);
        Assert.Equal(ActionStatus.Failed, Assert.Single(await _actions.ListForRequesterAsync(_adult.Id, 10)).Status);
    }

    [Fact]
    public async Task ReadOnlyCall_IsNotRecordedAsAnAction()
    {
        using var coordinator = new StubChatClient([Call("ReadWindow"), EchoToolResult]);
        var (response, run) = await StartAsync(_adult, "ReadWindow", coordinator);

        var call = (await run.NextPromptAsync(CancellationToken.None).AsTask().WaitAsync(TimeSpan.FromSeconds(10))).Call;
        run.TryComplete(call.CallId, DeviceToolResult.Ok("1 Button \"Save\""));

        Assert.Contains("Save", (await response.WaitAsync(TimeSpan.FromSeconds(10))).Text);
        Assert.Empty(await _actions.ListForRequesterAsync(_adult.Id, 10));
    }

    [Theory]
    [InlineData("RunShellCommand")]
    [InlineData("RunSkillScript")]
    public async Task HostCodeExecution_IsRefusedForNonAdminsAnAdministratorHasNotAllowed(string tool)
    {
        using var coordinator = new StubChatClient([Call(tool), EchoToolResult]);
        var (response, run) = await StartAsync(_adult, tool, coordinator);

        Assert.Contains("isolated sandbox", (await response.WaitAsync(TimeSpan.FromSeconds(10))).Text);
        Assert.False(run.HasPendingCall);
    }

    [Fact]
    public async Task HostCodeExecution_ReachesTheDeviceForAdministratorsAndAllowedMembers()
    {
        var allowed = new FamilyMember { Id = "kim", DisplayName = "Kim", Role = FamilyRole.Adult, AllowHostCodeExecution = true };
        var admin = new FamilyMember { Id = "pat", DisplayName = "Pat", Role = FamilyRole.Administrator };
        foreach (var member in new[] { allowed, admin })
        {
            using var coordinator = new StubChatClient([Call("RunShellCommand"), EchoToolResult]);
            var (response, run) = await StartAsync(member, "RunShellCommand", coordinator);

            var call = (await run.NextPromptAsync(CancellationToken.None).AsTask().WaitAsync(TimeSpan.FromSeconds(10))).Call;
            run.TryComplete(call.CallId, DeviceToolResult.Ok("exit code 0"));
            Assert.Contains("exit code 0", (await response.WaitAsync(TimeSpan.FromSeconds(10))).Text);
        }
    }
}

