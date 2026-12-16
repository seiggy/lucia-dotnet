using System.Threading.Channels;
using lucia.Agents.Harness;

namespace lucia.AgentHost.DeviceTools;

/// <summary>
/// One of a member's devices with the member app open: what it offers and its queue of events.
/// Registering again replaces what it offers but keeps the queue.
/// </summary>
public sealed class LinkedDevice(string memberId, string id)
{
    public string MemberId { get; } = memberId;

    public string Id { get; } = id;

    public string Name { get; set; } = id;

    public string Platform { get; set; } = "unknown";

    public string? Shell { get; set; }

    public IReadOnlyList<DeviceToolDeclaration> Tools { get; set; } = [];

    public DateTimeOffset LastSeen { get; set; }

    /// <summary>How many event requests are waiting right now; a device that's listening is online.</summary>
    public int Listening;

    internal Channel<DeviceLinkEvent> Events { get; } = Channel.CreateBounded<DeviceLinkEvent>(
        new BoundedChannelOptions(256) { FullMode = BoundedChannelFullMode.DropOldest });
}
