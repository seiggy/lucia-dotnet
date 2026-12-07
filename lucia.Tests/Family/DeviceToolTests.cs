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

        var call = await run.NextCallAsync(CancellationToken.None).AsTask().WaitAsync(TimeSpan.FromSeconds(10));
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

        var call = await run.NextCallAsync(CancellationToken.None).AsTask().WaitAsync(TimeSpan.FromSeconds(10));
        run.TryComplete(call.CallId, DeviceToolResult.Declined());

        Assert.Contains("declined", (await response.WaitAsync(TimeSpan.FromSeconds(10))).Text);
        Assert.Equal(ActionStatus.Failed, Assert.Single(await _actions.ListForRequesterAsync(_adult.Id, 10)).Status);
    }

    [Fact]
    public async Task ReadOnlyCall_IsNotRecordedAsAnAction()
    {
        using var coordinator = new StubChatClient([Call("ReadWindow"), EchoToolResult]);
        var (response, run) = await StartAsync(_adult, "ReadWindow", coordinator);

        var call = await run.NextCallAsync(CancellationToken.None).AsTask().WaitAsync(TimeSpan.FromSeconds(10));
        run.TryComplete(call.CallId, DeviceToolResult.Ok("1 Button \"Save\""));

        Assert.Contains("Save", (await response.WaitAsync(TimeSpan.FromSeconds(10))).Text);
        Assert.Empty(await _actions.ListForRequesterAsync(_adult.Id, 10));
    }
}

