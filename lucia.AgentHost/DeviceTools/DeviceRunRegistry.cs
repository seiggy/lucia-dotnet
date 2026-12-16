using System.Collections.Concurrent;
using lucia.AgentHost.Conversation;
using lucia.AgentHost.Conversation.Models;
using lucia.Agents.Harness;

namespace lucia.AgentHost.DeviceTools;

/// <summary>
/// Runs that can use a member's device tools. A run outlives the HTTP request that started it:
/// each request returns the next parked call or the final reply. Runs are in memory and end
/// after <see cref="RunLifetime"/>.
/// </summary>
public sealed class DeviceRunRegistry
{
    public static readonly TimeSpan RunLifetime = TimeSpan.FromDays(7);

    private readonly ConcurrentDictionary<string, DeviceRunHandle> _runs = new(StringComparer.Ordinal);

    public DeviceRunHandle Start(DeviceRun run, Func<CancellationToken, Task<ProcessingResult>> process)
    {
        Task<ProcessingResult> processing;
        using (DeviceRunScope.Begin(run))
        {
            processing = Task.Run(() => process(run.Stopped));
        }

        var handle = new DeviceRunHandle(run, processing);
        _runs[run.Id] = handle;
        run.StopAfter(RunLifetime);
        _ = processing.ContinueWith(_ => _runs.TryRemove(run.Id, out var _), TaskScheduler.Default);
        return handle;
    }

    /// <summary>The run, if it exists and belongs to the member.</summary>
    public DeviceRunHandle? Get(string runId, string memberId) =>
        _runs.TryGetValue(runId, out var handle) && handle.Run.MemberId == memberId ? handle : null;

    public void Stop(DeviceRunHandle handle) => handle.Run.Stop();

    public async Task<DeviceRunStep> NextStepAsync(DeviceRunHandle handle, CancellationToken cancellationToken)
    {
        using var waiting = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var prompt = handle.Run.NextPromptAsync(waiting.Token).AsTask();
        if (await Task.WhenAny(handle.Processing, prompt).ConfigureAwait(false) == prompt)
        {
            return DeviceRunStep.Next(await prompt.ConfigureAwait(false));
        }

        // Cancel the read so an abandoned waiter can't swallow a later call.
        await waiting.CancelAsync().ConfigureAwait(false);
        _runs.TryRemove(handle.Run.Id, out _);
        try
        {
            return DeviceRunStep.Finished(await handle.Processing.ConfigureAwait(false));
        }
        catch (OperationCanceledException)
        {
            return DeviceRunStep.Finished(ProcessingResult.LlmCompleted(
                ConversationResponse.FromLlm("Stopped. Nothing else was done.", conversationId: null)));
        }
    }
}
