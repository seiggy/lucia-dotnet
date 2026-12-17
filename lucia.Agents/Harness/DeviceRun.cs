using System.Collections.Concurrent;
using System.Text.Json;
using System.Threading.Channels;

namespace lucia.Agents.Harness;

/// <summary>
/// One assistant run that can use tools on a member's devices. Tool calls park here until a
/// device posts a result. Calls for the requesting device's own tools wait for that device to
/// collect them; calls for <see cref="RemoteTools"/> go through <see cref="Dispatch"/> to the
/// device that offers them, which can ask the member on the requesting device before it acts.
/// With <see cref="HibernateAfter"/> set, a call still waiting on a person or an offline device
/// after that long makes the run hibernate: the call stays parked and the agent stops, so the host
/// can save the run and resume it when the answer comes.
/// </summary>
public sealed class DeviceRun(string memberId, string deviceId, IReadOnlyList<DeviceToolDeclaration> tools)
{
    private readonly Channel<DeviceRunPrompt> _prompts = Channel.CreateUnbounded<DeviceRunPrompt>();
    private readonly ConcurrentDictionary<string, DeviceToolCall> _pending = new(StringComparer.Ordinal);
    private readonly CancellationTokenSource _stopped = new();

    public string Id { get; init; } = Guid.NewGuid().ToString("N");

    public string MemberId { get; } = memberId;

    /// <summary>The device the member is using for this run.</summary>
    public string DeviceId { get; } = deviceId;

    public IReadOnlyList<DeviceToolDeclaration> Tools { get; } = tools;

    /// <summary>Tools another of the member's devices runs, by tool name, with that device's id.</summary>
    public IReadOnlyDictionary<string, string> RemoteTools { get; init; } = new Dictionary<string, string>();

    /// <summary>Hands a call to another device; false when that device isn't connected.</summary>
    public Func<string, DeviceToolCall, bool>? Dispatch { get; init; }

    /// <summary>The shell commands run in, as the device that runs them named it; the assistant writes for it.</summary>
    public string? Shell { get; init; }

    /// <summary>
    /// Nobody is watching this run (an automation): every call already passed the automation's permissions,
    /// so a device's request for consent is answered yes rather than shown to anyone.
    /// </summary>
    public bool ApprovesConsent { get; init; }

    /// <summary>A device opened a web page for a chat: the chat's id and the address, so any device can reopen it.</summary>
    public Action<string, string>? PageOpened { get; init; }

    /// <summary>How long a call may wait on a person or an offline device before the run hibernates; null never hibernates.</summary>
    public TimeSpan? HibernateAfter { get; init; }

    /// <summary>Whether one of the member's devices is online; a call for an offline device counts as waiting.</summary>
    public Func<string, bool>? IsDeviceOnline { get; init; }

    public TimeProvider Time { get; init; } = TimeProvider.System;

    /// <summary>Something was queued for the requesting device.</summary>
    public Action? PromptQueued { get; set; }

    /// <summary>The call the run hibernated on, once it has.</summary>
    public DeviceToolCall? Hibernated { get; private set; }

    /// <summary>
    /// The run's messages so far: set when it hibernates, and given back when it's rebuilt so the
    /// agent carries on from them once <see cref="Resuming"/> has its result.
    /// </summary>
    public IReadOnlyList<Microsoft.Extensions.AI.ChatMessage>? SavedMessages { get; set; }

    /// <summary>On a rebuilt run, the parked call it was waiting on when it hibernated.</summary>
    public DeviceToolCall? Resuming { get; init; }

    /// <summary>True when the call is waiting for that device's result.</summary>
    public bool IsWaitingOn(string callId, string deviceId) => _pending.TryGetValue(callId, out var call) && call.DeviceId == deviceId;

    public bool HasPendingCall => !_pending.IsEmpty;

    public IEnumerable<DeviceToolCall> PendingCalls => _pending.Values;

    public CancellationToken Stopped => _stopped.Token;

    /// <summary>
    /// Parks a call for its device and waits for its result, for the run to stop, or (with
    /// <see cref="HibernateAfter"/>) for the run to hibernate. A call for a device that's offline
    /// waits for it when the run can hibernate; otherwise the agent hears that it isn't connected.
    /// </summary>
    public async Task<DeviceToolResult> RequestAsync(string name, JsonElement arguments, CancellationToken cancellationToken)
    {
        var owner = RemoteTools.TryGetValue(name, out var remote) ? remote : DeviceId;
        var call = new DeviceToolCall(name, arguments) { DeviceId = owner };
        _pending[call.CallId] = call;
        if (owner == DeviceId)
        {
            await _prompts.Writer.WriteAsync(new DeviceRunPrompt(call), cancellationToken).ConfigureAwait(false);
            PromptQueued?.Invoke();
        }
        else if (Dispatch?.Invoke(owner, call) != true)
        {
            if (HibernateAfter is null)
            {
                _pending.TryRemove(call.CallId, out _);
                return DeviceToolResult.Error("That device isn't connected right now. Ask the member to open Lucia on it.");
            }
            call.Delivered = false;
        }
        return await WaitAsync(call, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Waits for a parked call. Returns <see cref="DeviceToolResult.Hibernated"/> when it's still
    /// waiting on a person or an offline device after <see cref="HibernateAfter"/>; the call then stays parked.
    /// </summary>
    public async Task<DeviceToolResult> WaitAsync(DeviceToolCall call, CancellationToken cancellationToken)
    {
        var keep = false;
        try
        {
            using var waiting = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _stopped.Token);
            while (true)
            {
                if (HibernateAfter is not { } grace)
                {
                    return await call.Result.Task.WaitAsync(waiting.Token).ConfigureAwait(false);
                }
                try
                {
                    return await call.Result.Task.WaitAsync(grace, Time, waiting.Token).ConfigureAwait(false);
                }
                catch (TimeoutException) when (WaitsOnSomeone(call))
                {
                    keep = true;
                    Hibernated = call;
                    return DeviceToolResult.Hibernated();
                }
                catch (TimeoutException)
                {
                    // The device has it and is working on it; keep waiting in memory.
                }
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return DeviceToolResult.Error("The member stopped this.");
        }
        finally
        {
            if (!keep)
            {
                _pending.TryRemove(call.CallId, out _);
            }
        }
    }

    // A person has to act: the requesting device's own call (it may be on a consent card there), a consent
    // request, or a device that hasn't been sent the call or has gone offline.
    private bool WaitsOnSomeone(DeviceToolCall call) =>
        call.DeviceId == DeviceId || call.ConsentAction is not null || !call.Delivered || IsDeviceOnline?.Invoke(call.DeviceId) == false;

    /// <summary>
    /// Parks a call again after the run was rebuilt from storage. If the requesting device still has to
    /// run it or answer its consent request, that goes back in its queue.
    /// </summary>
    public void Restore(DeviceToolCall call)
    {
        _pending[call.CallId] = call;
        if (call.DeviceId == DeviceId || call.ConsentAction is not null)
        {
            _prompts.Writer.TryWrite(new DeviceRunPrompt(call, call.DeviceId == DeviceId ? null : call.ConsentAction));
        }
    }

    /// <summary>Sends a device the calls it missed while offline. True when any went out.</summary>
    public bool Redeliver(string deviceId)
    {
        var sent = false;
        foreach (var call in _pending.Values.Where(c => !c.Delivered && c.DeviceId == deviceId))
        {
            if (Dispatch?.Invoke(deviceId, call) == true)
            {
                call.Delivered = true;
                sent = true;
            }
        }
        return sent;
    }

    /// <summary>
    /// The next thing for the requesting device, in the order the agent asked. A prompt already
    /// answered, such as one restored after a hibernation and then answered from a card still open, is skipped.
    /// </summary>
    public async ValueTask<DeviceRunPrompt> NextPromptAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            var prompt = await _prompts.Reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            var call = prompt.Call;
            if (_pending.ContainsKey(call.CallId) && !call.Result.Task.IsCompleted && (!prompt.IsConsent || call.ConsentAction is not null))
            {
                return prompt;
            }
        }
    }

    /// <summary>Completes one of the requesting device's own calls.</summary>
    public bool TryComplete(string callId, DeviceToolResult result) => TryComplete(callId, DeviceId, result);

    /// <summary>Completes a call, but only for the device it was sent to.</summary>
    public bool TryComplete(string callId, string deviceId, DeviceToolResult result) =>
        _pending.TryGetValue(callId, out var call) && call.DeviceId == deviceId && call.Result.TrySetResult(result);

    /// <summary>
    /// The device running a remote call needs the member's yes first: <paramref name="action"/> is
    /// what it will do. The member answers on the device they're using.
    /// </summary>
    public bool RequestConsent(string callId, string deviceId, string action)
    {
        if (!_pending.TryGetValue(callId, out var call) || call.DeviceId != deviceId || call.DeviceId == DeviceId
            || call.ConsentAction is not null)
        {
            return false;
        }
        call.ConsentAction = action;
        if (!_prompts.Writer.TryWrite(new DeviceRunPrompt(call, action)))
        {
            return false;
        }
        PromptQueued?.Invoke();
        return true;
    }

    /// <summary>
    /// The member's answer to a consent request. Returns the call so the host can tell its device,
    /// or null if no consent is waiting. A no declines the call here.
    /// </summary>
    public DeviceToolCall? AnswerConsent(string callId, bool allow)
    {
        if (!_pending.TryGetValue(callId, out var call) || call.ConsentAction is null)
        {
            return null;
        }
        call.ConsentAction = null;
        if (!allow)
        {
            call.Result.TrySetResult(DeviceToolResult.Declined());
        }
        return call;
    }

    public void Stop() => _stopped.Cancel();

    /// <summary>Ends the run after a while, so one the app abandoned doesn't stay in memory forever.</summary>
    public void StopAfter(TimeSpan lifetime) => _stopped.CancelAfter(lifetime);
}
