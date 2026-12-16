using System.Collections.Concurrent;
using lucia.Agents.Harness;

namespace lucia.AgentHost.DeviceTools;

/// <summary>
/// The member app instances that are open, per member. Each device registers what it offers and
/// then keeps asking for events, so a run started on one device can use another's tools and every
/// device hears when a chat changes. In memory: devices register again after a restart.
/// </summary>
public sealed class DeviceLinkRegistry(TimeProvider time)
{
    /// <summary>A device that hasn't asked for events this long is offline.</summary>
    public static readonly TimeSpan OnlineWindow = TimeSpan.FromSeconds(75);

    private const int MaxHomes = 5_000;

    private readonly ConcurrentDictionary<(string Member, string Device), LinkedDevice> _devices = new();
    private readonly ConcurrentDictionary<(string Member, string Conversation), string> _homes = new();

    public LinkedDevice Register(string memberId, string deviceId, string name, string platform, string? shell, IReadOnlyList<DeviceToolDeclaration> tools)
    {
        var device = _devices.GetOrAdd((memberId, deviceId), key => new LinkedDevice(key.Member, key.Device));
        device.Name = name;
        device.Platform = platform;
        device.Shell = shell;
        device.Tools = tools;
        device.LastSeen = time.GetUtcNow();
        return device;
    }

    public IReadOnlyList<LinkedDevice> List(string memberId) =>
        [.. _devices.Values.Where(d => d.MemberId == memberId).OrderBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase)];

    public LinkedDevice? Find(string memberId, string deviceId) => _devices.GetValueOrDefault((memberId, deviceId));

    public bool IsOnline(LinkedDevice device) =>
        Volatile.Read(ref device.Listening) > 0 || time.GetUtcNow() - device.LastSeen < OnlineWindow;

    /// <summary>
    /// Waits up to <paramref name="wait"/> for the device's events and returns them, or none when
    /// the wait ends. Null when the device hasn't registered for this member.
    /// </summary>
    public async Task<IReadOnlyList<DeviceLinkEvent>?> WaitAsync(string memberId, string deviceId, TimeSpan wait, CancellationToken cancellationToken)
    {
        if (Find(memberId, deviceId) is not { } device)
        {
            return null;
        }

        device.LastSeen = time.GetUtcNow();
        Interlocked.Increment(ref device.Listening);
        try
        {
            if (!device.Events.Reader.TryPeek(out _) && wait > TimeSpan.Zero)
            {
                using var timeout = new CancellationTokenSource(wait, time);
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
                try
                {
                    await device.Events.Reader.WaitToReadAsync(linked.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    // The wait ended with nothing new.
                }
            }

            var events = new List<DeviceLinkEvent>();
            while (events.Count < 32 && device.Events.Reader.TryRead(out var next))
            {
                events.Add(next);
            }
            return events;
        }
        finally
        {
            Interlocked.Decrement(ref device.Listening);
            device.LastSeen = time.GetUtcNow();
        }
    }

    /// <summary>Queues an event for one device. False when that device isn't online.</summary>
    public bool Publish(string memberId, string deviceId, DeviceLinkEvent linkEvent) =>
        Find(memberId, deviceId) is { } device && IsOnline(device) && device.Events.Writer.TryWrite(linkEvent);

    /// <summary>Tells the member's other devices that a chat changed.</summary>
    public void PublishSession(string memberId, string conversationId, string? exceptDeviceId)
    {
        foreach (var device in List(memberId).Where(d => d.Id != exceptDeviceId))
        {
            device.Events.Writer.TryWrite(DeviceLinkEvent.ForSession(conversationId));
        }
    }

    /// <summary>Records the device a chat's tools run on, the first time only.</summary>
    public void SetHome(string memberId, string conversationId, string deviceId)
    {
        if (_homes.Count >= MaxHomes)
        {
            _homes.Clear();
        }
        _homes.TryAdd((memberId, conversationId), deviceId);
    }

    public string? HomeOf(string memberId, string conversationId) => _homes.GetValueOrDefault((memberId, conversationId));
}
