using System.Collections.Concurrent;
using System.Text.Json;
using lucia.AgentHost.Conversation;
using lucia.AgentHost.Conversation.Models;
using lucia.Agents.Harness;
using Microsoft.Extensions.AI;

namespace lucia.AgentHost.DeviceTools;

/// <summary>
/// Runs that can use a member's device tools. A run outlives the HTTP request that started it:
/// each request returns the next parked call or the final reply. A run with a recipe that waits on
/// a person or an offline device for <see cref="HibernateAfter"/> is saved to
/// <see cref="HibernatedRunStore"/> and dropped from memory; <see cref="GetAsync"/> wakes it again
/// with the same id when its answer comes. Runs end after <see cref="RunLifetime"/>.
/// </summary>
public sealed partial class DeviceRunRegistry(HibernatedRunStore? store = null, TimeProvider? time = null, ILogger<DeviceRunRegistry>? logger = null)
{
    public static readonly TimeSpan RunLifetime = TimeSpan.FromDays(7);

    public static readonly TimeSpan DefaultHibernateAfter = TimeSpan.FromMinutes(2);

    /// <summary>How long a run waits on a person or an offline device before it hibernates.</summary>
    public TimeSpan HibernateAfter { get; init; } = DefaultHibernateAfter;

    private readonly ConcurrentDictionary<string, DeviceRunHandle> _runs = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, Lazy<Task<DeviceRunHandle?>>> _waking = new(StringComparer.Ordinal);
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly ILogger _logger = (ILogger?)logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;

    /// <summary>Rebuilds a hibernated run and starts it again through <see cref="Start"/>.</summary>
    public Func<HibernatedRun, DeviceRunHandle>? Waker { get; set; }

    /// <summary>A run has something for the device that started it while nobody is asking: member, device, run, chat.</summary>
    public Action<string, string, string, string?>? Notify { get; set; }

    public DeviceRunHandle Start(DeviceRun run, Func<CancellationToken, Task<ProcessingResult>> process, DeviceRunRecipe? recipe = null)
    {
        Task<ProcessingResult> processing;
        using (DeviceRunScope.Begin(run))
        {
            processing = Task.Run(() => process(run.Stopped));
        }

        var handle = new DeviceRunHandle(run, processing) { Recipe = recipe, Started = _time.GetUtcNow() };
        _runs[run.Id] = handle;
        run.StopAfter(RunLifetime);
        run.PromptQueued = () =>
        {
            if (Volatile.Read(ref handle.Waiters) == 0)
            {
                Notify?.Invoke(run.MemberId, run.DeviceId, run.Id, recipe?.ConversationId);
            }
        };
        _ = processing.ContinueWith(task => FinishedAsync(handle, task), TaskScheduler.Default).Unwrap();
        return handle;
    }

    /// <summary>The run in memory, if it exists and belongs to the member.</summary>
    public DeviceRunHandle? Get(string runId, string memberId) =>
        _runs.TryGetValue(runId, out var handle) && handle.Run.MemberId == memberId ? handle : null;

    /// <summary>The run, woken from storage when it hibernated. Null when it has ended or isn't the member's.</summary>
    public async Task<DeviceRunHandle?> GetAsync(string runId, string memberId, CancellationToken ct = default)
    {
        if (Get(runId, memberId) is { } live)
        {
            return live;
        }
        if (store is null || Waker is null)
        {
            return null;
        }
        var waking = _waking.GetOrAdd(runId, id => new Lazy<Task<DeviceRunHandle?>>(() => WakeStoredAsync(id, memberId)));
        try
        {
            return await waking.Value.WaitAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            _waking.TryRemove(new KeyValuePair<string, Lazy<Task<DeviceRunHandle?>>>(runId, waking));
        }
    }

    /// <summary>Stops a run, whether it's in memory or hibernated. False when there's none.</summary>
    public async Task<bool> StopAsync(string runId, string memberId, CancellationToken ct = default)
    {
        if (Get(runId, memberId) is { } live)
        {
            live.Run.Stop();
            return true;
        }
        return store is not null && await store.DeleteAsync(memberId, runId, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// A device came online: send it the calls it missed, wake hibernated runs waiting for it, and
    /// point it back at runs it started that are waiting on it.
    /// </summary>
    public async Task DeviceOnlineAsync(string memberId, string deviceId, CancellationToken ct = default)
    {
        foreach (var handle in _runs.Values.Where(h => h.Run.MemberId == memberId))
        {
            handle.Run.Redeliver(deviceId);
        }
        if (store is null)
        {
            return;
        }
        foreach (var saved in await store.ListAsync(memberId, ct).ConfigureAwait(false))
        {
            if (_runs.ContainsKey(saved.RunId))
            {
                continue;
            }
            if (saved.Call is { Delivered: false } call && call.DeviceId == deviceId)
            {
                (await GetAsync(saved.RunId, memberId, ct).ConfigureAwait(false))?.Run.Redeliver(deviceId);
            }
            else if (saved.Recipe.DeviceId == deviceId && (saved.Call.DeviceId == deviceId || saved.Call.ConsentAction is not null))
            {
                Notify?.Invoke(memberId, deviceId, saved.RunId, saved.Recipe.ConversationId);
            }
        }
    }

    public async Task<DeviceRunStep> NextStepAsync(DeviceRunHandle handle, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref handle.Waiters);
        try
        {
            using var waiting = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var prompt = handle.Run.NextPromptAsync(waiting.Token).AsTask();
            if (await Task.WhenAny(handle.Processing, prompt).ConfigureAwait(false) == prompt)
            {
                return DeviceRunStep.Next(await prompt.ConfigureAwait(false));
            }

            // Cancel the read so an abandoned waiter can't swallow a later call.
            await waiting.CancelAsync().ConfigureAwait(false);
            try
            {
                var result = await handle.Processing.ConfigureAwait(false);
                if (handle.Run.Hibernated is { } paused)
                {
                    return DeviceRunStep.Paused(paused, result);
                }
                _runs.TryRemove(new KeyValuePair<string, DeviceRunHandle>(handle.Run.Id, handle));
                return DeviceRunStep.Finished(result);
            }
            catch (OperationCanceledException)
            {
                return DeviceRunStep.Finished(ProcessingResult.LlmCompleted(
                    ConversationResponse.FromLlm("Stopped. Nothing else was done.", conversationId: null)));
            }
        }
        finally
        {
            Interlocked.Decrement(ref handle.Waiters);
        }
    }

    // Saves a run that hibernated; forgets the saved copy of one that finished.
    private async Task FinishedAsync(DeviceRunHandle handle, Task<ProcessingResult> processing)
    {
        var run = handle.Run;
        try
        {
            if (run.Hibernated is { } call && handle.Recipe is { } recipe && store is not null && run.SavedMessages is { } messages
                && processing.IsCompletedSuccessfully)
            {
                var conversationId = processing.Result.ConversationId ?? recipe.ConversationId;
                var saved = new HibernatedRun
                {
                    RunId = run.Id,
                    Recipe = recipe with
                    {
                        ConversationId = conversationId,
                        Request = recipe.Request with { Context = recipe.Request.Context with { ConversationId = conversationId } },
                        Active = recipe.Active + (_time.GetUtcNow() - handle.Started),
                    },
                    Call = HibernatedCall.From(call),
                    Messages = JsonSerializer.SerializeToElement(messages, AIJsonUtilities.DefaultOptions),
                    At = _time.GetUtcNow(),
                };
                await store.SaveAsync(saved).ConfigureAwait(false);
                _runs.TryRemove(new KeyValuePair<string, DeviceRunHandle>(run.Id, handle));
                // An answer that came in while the run was being saved wakes it straight away.
                if (call.Completion.IsCompletedSuccessfully)
                {
                    Wake(saved, call.Completion.Result);
                }
                return;
            }
            if (run.Resuming is not null && store is not null)
            {
                await store.DeleteAsync(run.MemberId, run.Id).ConfigureAwait(false);
            }
        }
        catch (Exception exception)
        {
            LogSaveFailed(_logger, run.Id, exception);
        }
        finally
        {
            _runs.TryRemove(new KeyValuePair<string, DeviceRunHandle>(run.Id, handle));
        }
    }

    private async Task<DeviceRunHandle?> WakeStoredAsync(string runId, string memberId)
    {
        if (Get(runId, memberId) is { } live)
        {
            return live;
        }
        if (await store!.GetAsync(memberId, runId).ConfigureAwait(false) is not { } saved)
        {
            return null;
        }
        if (_time.GetUtcNow() - saved.At > RunLifetime)
        {
            await store.DeleteAsync(memberId, runId).ConfigureAwait(false);
            return null;
        }
        return Wake(saved, null);
    }

    private DeviceRunHandle Wake(HibernatedRun saved, DeviceToolResult? answered)
    {
        var handle = Waker!(saved);
        if (answered is not null)
        {
            handle.Run.TryComplete(saved.Call.CallId, saved.Call.DeviceId, answered);
        }
        return handle;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Couldn't save or clear hibernated run {RunId}")]
    private static partial void LogSaveFailed(ILogger logger, string runId, Exception exception);
}
