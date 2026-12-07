using System.Text.Json;
using lucia.AgentHost.Conversation;
using lucia.AgentHost.Conversation.Models;
using lucia.AgentHost.DeviceTools;
using lucia.Agents.Harness;

namespace lucia.Tests.Family;

public sealed class DeviceRunRegistryTests
{
    private static readonly JsonElement NoArguments = JsonDocument.Parse("{}").RootElement.Clone();

    private static ProcessingResult Reply(string text) => ProcessingResult.LlmCompleted(ConversationResponse.FromLlm(text, "c1"));

    // Stands in for the harness: asks the device once, then answers with what it said.
    private static async Task<ProcessingResult> AskDeviceOnceAsync(CancellationToken ct)
    {
        var result = await DeviceRunScope.Current!.RequestAsync("ListWindows", NoArguments, ct);
        return Reply(result.Output);
    }

    [Fact]
    public async Task Steps_HandOutParkedCalls_ThenTheReply_AndForgetFinishedRuns()
    {
        var registry = new DeviceRunRegistry();
        var handle = registry.Start(new DeviceRun("alex", "pc", []), AskDeviceOnceAsync);

        var first = await registry.NextStepAsync(handle, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal("ListWindows", first.Call!.Name);
        Assert.Same(handle, registry.Get(handle.Run.Id, "alex"));
        Assert.Null(registry.Get(handle.Run.Id, "sam"));

        handle.Run.TryComplete(first.Call.CallId, DeviceToolResult.Ok("Untitled - Notepad"));
        var second = await registry.NextStepAsync(handle, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal("Untitled - Notepad", second.Result!.Response!.Text);
        Assert.Null(registry.Get(handle.Run.Id, "alex"));
    }

    [Fact]
    public async Task Stopping_ReleasesAParkedCall()
    {
        var registry = new DeviceRunRegistry();
        var handle = registry.Start(new DeviceRun("alex", "pc", []), AskDeviceOnceAsync);
        await registry.NextStepAsync(handle, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));

        registry.Stop(handle);
        var step = await registry.NextStepAsync(handle, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Contains("stopped", step.Result!.Response!.Text, StringComparison.OrdinalIgnoreCase);
    }
}
