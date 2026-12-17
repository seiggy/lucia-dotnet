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

        await registry.StopAsync(handle.Run.Id, "alex");
        var step = await registry.NextStepAsync(handle, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Contains("stopped", step.Result!.Response!.Text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ARunWaitingOnTheMember_Hibernates_ThenWakesFromStorageWithItsAnswer()
    {
        using var environment = await lucia.Tests.Data.Providers.SqliteStoreEnvironment.CreateAsync();
        var store = new HibernatedRunStore(new lucia.Data.Sqlite.SqliteMemberDocumentStore(environment.Config));
        var registry = new DeviceRunRegistry(store);
        var links = new DeviceLinkRegistry(TimeProvider.System);
        var recipe = new DeviceRunRecipe
        {
            MemberId = "alex",
            DeviceId = "pc",
            From = "Alex's PC",
            ConversationId = "c1",
            Request = new ConversationRequest { Text = "what's open?", Context = new ConversationContext { ConversationId = "c1" } },
            Tools = [new DeviceToolDeclaration("ListWindows", "Lists windows.", NoArguments)],
        };
        // Stands in for the harness: asks once; on a rebuilt run, waits for the parked call instead.
        static async Task<ProcessingResult> ProcessAsync(CancellationToken ct)
        {
            var run = DeviceRunScope.Current!;
            var result = run.Resuming is { } call ? await run.WaitAsync(call, ct) : await run.RequestAsync("ListWindows", NoArguments, ct);
            if (run.Hibernated is not null)
            {
                run.SavedMessages = [new Microsoft.Extensions.AI.ChatMessage(Microsoft.Extensions.AI.ChatRole.User, "what's open?")];
            }
            return Reply(result.Output);
        }
        registry.Waker = saved => registry.Start(
            recipe.Create(links, null, registry.HibernateAfter, saved.RunId, saved.Call.ToCall(),
                saved.Messages.Deserialize<List<Microsoft.Extensions.AI.ChatMessage>>(Microsoft.Extensions.AI.AIJsonUtilities.DefaultOptions)),
            ProcessAsync, saved.Recipe);
        var first = new DeviceRun("alex", "pc", recipe.Tools) { HibernateAfter = TimeSpan.FromMilliseconds(50) };
        var handle = registry.Start(first, ProcessAsync, recipe);
        var asked = await registry.NextStepAsync(handle, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));

        var paused = await registry.NextStepAsync(handle, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(asked.Call!.CallId, paused.Waiting!.CallId);
        HibernatedRun? saved = null;
        for (var i = 0; i < 200 && (saved = await store.GetAsync("alex", first.Id)) is null; i++)
        {
            await Task.Delay(20);
        }
        Assert.NotNull(saved);
        Assert.Null(registry.Get(first.Id, "alex"));
        Assert.Null(await registry.GetAsync(first.Id, "sam"));

        var woken = (await registry.GetAsync(first.Id, "alex"))!;
        // Answered from the card the app still had open: the restored prompt is stale and skipped, so the next step is the reply.
        Assert.True(woken.Run.TryComplete(asked.Call.CallId, DeviceToolResult.Ok("Untitled - Notepad")));
        var reply = await registry.NextStepAsync(woken, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal("Untitled - Notepad", reply.Result!.Response!.Text);
        for (var i = 0; i < 200 && await store.GetAsync("alex", first.Id) is not null; i++)
        {
            await Task.Delay(20);
        }
        Assert.Null(await store.GetAsync("alex", first.Id));
    }

    [Fact]
    public async Task ACallForAnOfflineDevice_Waits_AndGoesOutWhenTheDeviceIsBack()
    {
        var online = false;
        var sent = new List<string>();
        var run = new DeviceRun("alex", "pc", [])
        {
            RemoteTools = new Dictionary<string, string> { ["OpenWebPage"] = "phone" },
            Dispatch = (device, call) => { if (online) { sent.Add(call.CallId); } return online; },
            HibernateAfter = TimeSpan.FromSeconds(30),
        };

        var waiting = run.RequestAsync("OpenWebPage", NoArguments, CancellationToken.None);
        var call = Assert.Single(run.PendingCalls);
        Assert.False(call.Delivered);
        Assert.False(waiting.IsCompleted);

        online = true;
        Assert.True(run.Redeliver("phone"));
        Assert.Equal([call.CallId], sent);
        run.TryComplete(call.CallId, "phone", DeviceToolResult.Ok("Opened."));

        Assert.Equal("Opened.", (await waiting.WaitAsync(TimeSpan.FromSeconds(10))).Output);
    }
}
