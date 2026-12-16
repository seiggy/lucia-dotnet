using System.Text.Json;
using lucia.AgentHost.DeviceTools;
using lucia.Agents.Harness;
using Microsoft.Extensions.Time.Testing;

namespace lucia.Tests.Family;

/// <summary>
/// Cross-device runs: a call for a tool another of the member's devices offers goes to that
/// device, and when that device needs a yes it asks the member on the device they're using.
/// </summary>
public sealed class DeviceLinkTests
{
    private static readonly JsonElement NoArguments = JsonDocument.Parse("{}").RootElement;

    private static DeviceToolDeclaration Tool(string name) => new(name, name, JsonDocument.Parse("""{"type":"object"}""").RootElement);

    private static DeviceRun PhoneRunWithDesktopTools(List<(string Device, DeviceToolCall Call)> dispatched, bool online = true) =>
        new("alex", "alex-phone", [Tool("ios_get_location"), Tool("RunShellCommand")])
        {
            RemoteTools = new Dictionary<string, string> { ["RunShellCommand"] = "alex-pc" },
            Dispatch = (device, call) =>
            {
                dispatched.Add((device, call));
                return online;
            },
        };

    [Fact]
    public async Task RemoteToolCall_GoesToTheOwningDevice_AndResumesWithItsResult()
    {
        var dispatched = new List<(string Device, DeviceToolCall Call)>();
        var run = PhoneRunWithDesktopTools(dispatched);

        var result = run.RequestAsync("RunShellCommand", NoArguments, CancellationToken.None);

        var (device, call) = Assert.Single(dispatched);
        Assert.Equal("alex-pc", device);
        Assert.Equal("alex-pc", call.DeviceId);
        Assert.False(run.TryComplete(call.CallId, "alex-phone", DeviceToolResult.Ok("spoofed")));
        Assert.True(run.TryComplete(call.CallId, "alex-pc", DeviceToolResult.Ok("done")));
        Assert.Equal("done", (await result).Output);
    }

    [Fact]
    public async Task LocalToolCall_StillParksForTheRequestingDevice()
    {
        var dispatched = new List<(string Device, DeviceToolCall Call)>();
        var run = PhoneRunWithDesktopTools(dispatched);

        var result = run.RequestAsync("ios_get_location", NoArguments, CancellationToken.None);
        var prompt = await run.NextPromptAsync(CancellationToken.None);

        Assert.Empty(dispatched);
        Assert.False(prompt.IsConsent);
        Assert.Equal("alex-phone", prompt.Call.DeviceId);
        Assert.True(run.TryComplete(prompt.Call.CallId, DeviceToolResult.Ok("here")));
        Assert.Equal("here", (await result).Output);
    }

    [Fact]
    public async Task RemoteCall_ToADeviceThatIsNotConnected_FailsInsteadOfWaiting()
    {
        var run = PhoneRunWithDesktopTools([], online: false);

        var result = await run.RequestAsync("RunShellCommand", NoArguments, CancellationToken.None);

        Assert.Equal(DeviceToolResult.ErrorStatus, result.Status);
        Assert.Contains("isn't connected", result.Output);
    }

    [Fact]
    public async Task RemoteConsent_IsAskedOnTheRequestingDevice_AndAYesReachesTheOwningDevice()
    {
        var dispatched = new List<(string Device, DeviceToolCall Call)>();
        var run = PhoneRunWithDesktopTools(dispatched);
        _ = run.RequestAsync("RunShellCommand", NoArguments, CancellationToken.None);
        var call = dispatched[0].Call;

        Assert.False(run.RequestConsent(call.CallId, "alex-phone", "Run dir"));
        Assert.True(run.RequestConsent(call.CallId, "alex-pc", "Run dir"));
        var prompt = await run.NextPromptAsync(CancellationToken.None);

        Assert.True(prompt.IsConsent);
        Assert.Equal("Run dir", prompt.ConsentAction);
        Assert.Same(call, run.AnswerConsent(call.CallId, allow: true));
        Assert.Null(run.AnswerConsent(call.CallId, allow: true));
    }

    [Fact]
    public async Task RemoteConsent_AnsweredNo_DeclinesTheCall()
    {
        var dispatched = new List<(string Device, DeviceToolCall Call)>();
        var run = PhoneRunWithDesktopTools(dispatched);
        var result = run.RequestAsync("RunShellCommand", NoArguments, CancellationToken.None);
        var call = dispatched[0].Call;
        run.RequestConsent(call.CallId, "alex-pc", "Run dir");

        run.AnswerConsent(call.CallId, allow: false);

        Assert.Equal(DeviceToolResult.DeclinedStatus, (await result).Status);
    }

    [Fact]
    public async Task Events_ReachOnlyTheirDevice_AndSessionUpdatesSkipTheSender()
    {
        var time = new FakeTimeProvider();
        var links = new DeviceLinkRegistry(time);
        links.Register("alex", "alex-pc", "Desk", "windows", null, [Tool("RunShellCommand")]);
        links.Register("alex", "alex-phone", "iPhone", "ios", null, []);
        links.Register("sam", "sam-pad", "iPad", "ios", null, []);

        links.PublishSession("alex", "conv-1", exceptDeviceId: "alex-phone");

        var desk = await links.WaitAsync("alex", "alex-pc", TimeSpan.Zero, CancellationToken.None);
        Assert.Equal("conv-1", Assert.Single(desk!).ConversationId);
        Assert.Empty((await links.WaitAsync("alex", "alex-phone", TimeSpan.Zero, CancellationToken.None))!);
        Assert.Empty((await links.WaitAsync("sam", "sam-pad", TimeSpan.Zero, CancellationToken.None))!);
        Assert.Null(await links.WaitAsync("sam", "alex-pc", TimeSpan.Zero, CancellationToken.None));
    }

    [Fact]
    public async Task ADevice_IsOnlineWhileItKeepsListening()
    {
        var time = new FakeTimeProvider();
        var links = new DeviceLinkRegistry(time);
        var desk = links.Register("alex", "alex-pc", "Desk", "windows", null, []);
        Assert.True(links.IsOnline(desk));

        time.Advance(TimeSpan.FromMinutes(2));
        Assert.False(links.IsOnline(desk));

        await links.WaitAsync("alex", "alex-pc", TimeSpan.Zero, CancellationToken.None);
        Assert.True(links.IsOnline(desk));
    }

    [Fact]
    public void ASessionKeepsTheDeviceItStartedOn()
    {
        var links = new DeviceLinkRegistry(TimeProvider.System);

        links.SetHome("alex", "conv-1", "alex-pc");
        links.SetHome("alex", "conv-1", "alex-phone");

        Assert.Equal("alex-pc", links.HomeOf("alex", "conv-1"));
        Assert.Null(links.HomeOf("sam", "conv-1"));
    }
}
