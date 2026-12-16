using System.Collections.Concurrent;
using System.Text.Json;
using System.Threading.Channels;

namespace lucia.Agents.Harness;

/// <summary>
/// One assistant run that can use tools on a member's devices. Tool calls park here until a
/// device posts a result. Calls for the requesting device's own tools wait for that device to
/// collect them; calls for <see cref="RemoteTools"/> go through <see cref="Dispatch"/> to the
/// device that offers them, which can ask the member on the requesting device before it acts.
/// </summary>
public sealed class DeviceRun(string memberId, string deviceId, IReadOnlyList<DeviceToolDeclaration> tools)
{
    private readonly Channel<DeviceRunPrompt> _prompts = Channel.CreateUnbounded<DeviceRunPrompt>();
    private readonly ConcurrentDictionary<string, DeviceToolCall> _pending = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, byte> _consentAsked = new(StringComparer.Ordinal);
    private readonly CancellationTokenSource _stopped = new();

    public string Id { get; } = Guid.NewGuid().ToString("N");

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

    /// <summary>True when the call is waiting for that device's result.</summary>
    public bool IsWaitingOn(string callId, string deviceId) => _pending.TryGetValue(callId, out var call) && call.DeviceId == deviceId;

    public bool HasPendingCall => !_pending.IsEmpty;

    public CancellationToken Stopped => _stopped.Token;

    /// <summary>
    /// Parks a call for its device and waits for its result or for the run to stop. Device runs come
    /// from the member app, where a consent card can sit unseen for hours, so a call has no timeout.
    /// </summary>
    public async Task<DeviceToolResult> RequestAsync(string name, JsonElement arguments, CancellationToken cancellationToken)
    {
        var owner = RemoteTools.TryGetValue(name, out var remote) ? remote : DeviceId;
        var call = new DeviceToolCall(name, arguments) { DeviceId = owner };
        _pending[call.CallId] = call;
        try
        {
            if (owner == DeviceId)
            {
                await _prompts.Writer.WriteAsync(new DeviceRunPrompt(call), cancellationToken).ConfigureAwait(false);
            }
            else if (Dispatch?.Invoke(owner, call) != true)
            {
                return DeviceToolResult.Error("That device isn't connected right now. Ask the member to open Lucia on it.");
            }

            using var waiting = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _stopped.Token);
            return await call.Result.Task.WaitAsync(waiting.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return DeviceToolResult.Error("The member stopped this.");
        }
        finally
        {
            _pending.TryRemove(call.CallId, out _);
            _consentAsked.TryRemove(call.CallId, out _);
        }
    }

    /// <summary>The next thing for the requesting device, in the order the agent asked.</summary>
    public ValueTask<DeviceRunPrompt> NextPromptAsync(CancellationToken cancellationToken) =>
        _prompts.Reader.ReadAsync(cancellationToken);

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
            || !_consentAsked.TryAdd(callId, 0))
        {
            return false;
        }
        return _prompts.Writer.TryWrite(new DeviceRunPrompt(call, action));
    }

    /// <summary>
    /// The member's answer to a consent request. Returns the call so the host can tell its device,
    /// or null if no consent is waiting. A no declines the call here.
    /// </summary>
    public DeviceToolCall? AnswerConsent(string callId, bool allow)
    {
        if (!_consentAsked.TryRemove(callId, out _) || !_pending.TryGetValue(callId, out var call))
        {
            return null;
        }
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
