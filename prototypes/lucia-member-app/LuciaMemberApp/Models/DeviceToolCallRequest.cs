using System.Text.Json;

namespace LuciaMemberApp.Models;

/// <summary>A device tool call the server parked for this device to run.</summary>
public sealed record DeviceToolCallRequest(string CallId, string Name, JsonElement Arguments);
