using System.Text.Json;

namespace LuciaMemberApp.Models;

/// <summary>Another of the member's devices wants to run a call for this chat and needs a yes here first.</summary>
public sealed record DeviceConsentPrompt(string CallId, string Name, JsonElement Arguments, string DeviceId, string DeviceName, string Action);
