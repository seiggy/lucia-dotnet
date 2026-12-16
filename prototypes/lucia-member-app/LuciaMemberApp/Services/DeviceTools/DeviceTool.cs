using System.Text.Json;

namespace LuciaMemberApp.Services.DeviceTools;

/// <summary>
/// A tool Lucia can run on this device. <see cref="Describe"/> turns a call into the sentence
/// the member sees on the consent card and in the chat, so they know exactly what will happen.
/// <see cref="AsksFor"/> decides consent per call when it depends on the arguments, such as an
/// MCP tool its server marks read-only; otherwise <see cref="ChangesState"/> decides.
/// </summary>
public sealed record DeviceTool(
    string Name,
    string Description,
    string InputSchemaJson,
    bool ChangesState,
    Func<JsonElement, string> Describe,
    Func<JsonElement, Task<string>> RunAsync,
    Func<JsonElement, bool>? AsksFor = null)
{
    public bool NeedsConsent(JsonElement arguments) => AsksFor?.Invoke(arguments) ?? ChangesState;
}
