using System.Collections.Concurrent;
using System.Text.Json;
using System.Threading.Channels;

namespace lucia.Agents.Harness;

/// <summary>
/// One assistant run that can use tools on a member's device. Tool calls park here until the
/// device posts a result; the host hands each parked call to the device as it appears.
/// </summary>
public sealed class DeviceRun(string memberId, string deviceId, IReadOnlyList<DeviceToolDeclaration> tools)
{
    public static readonly TimeSpan CallTimeout = TimeSpan.FromMinutes(5);

    private readonly Channel<DeviceToolCall> _calls = Channel.CreateUnbounded<DeviceToolCall>();
    private readonly ConcurrentDictionary<string, DeviceToolCall> _pending = new(StringComparer.Ordinal);
    private readonly CancellationTokenSource _stopped = new();

    public string Id { get; } = Guid.NewGuid().ToString("N");

    public string MemberId { get; } = memberId;

    public string DeviceId { get; } = deviceId;

    public IReadOnlyList<DeviceToolDeclaration> Tools { get; } = tools;

    public bool HasPendingCall => !_pending.IsEmpty;

    public CancellationToken Stopped => _stopped.Token;

    /// <summary>
    /// Parks a call for the device and waits for its result, the run to stop, or the timeout.
    /// </summary>
    public async Task<DeviceToolResult> RequestAsync(string name, JsonElement arguments, CancellationToken cancellationToken)
    {
        var call = new DeviceToolCall(name, arguments);
        _pending[call.CallId] = call;
        try
        {
            await _calls.Writer.WriteAsync(call, cancellationToken).ConfigureAwait(false);
            using var waiting = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _stopped.Token);
            waiting.CancelAfter(CallTimeout);
            return await call.Result.Task.WaitAsync(waiting.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return _stopped.IsCancellationRequested
                ? DeviceToolResult.Error("The member stopped this.")
                : DeviceToolResult.Error("The device didn't respond in time.");
        }
        finally
        {
            _pending.TryRemove(call.CallId, out _);
        }
    }

    /// <summary>The next call for the device, in the order the agent made them.</summary>
    public ValueTask<DeviceToolCall> NextCallAsync(CancellationToken cancellationToken) =>
        _calls.Reader.ReadAsync(cancellationToken);

    public bool TryComplete(string callId, DeviceToolResult result) =>
        _pending.TryGetValue(callId, out var call) && call.Result.TrySetResult(result);

    public void Stop() => _stopped.Cancel();

    /// <summary>Caps how long the run can go on, however many calls it makes.</summary>
    public void StopAfter(TimeSpan lifetime) => _stopped.CancelAfter(lifetime);
}

