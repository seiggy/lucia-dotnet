namespace LuciaMemberApp.Models;

/// <summary>One of the member's devices with Lucia open, as the server last heard from it.</summary>
public sealed record LinkedDeviceInfo(string Id, string Name, string Platform, string? Shell, bool Online, DateTimeOffset LastSeenAt, List<string> Tools);
