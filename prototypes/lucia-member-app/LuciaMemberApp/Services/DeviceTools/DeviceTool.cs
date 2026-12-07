using System.Text.Json;

namespace LuciaMemberApp.Services.DeviceTools;

/// <summary>
/// A tool Lucia can run on this device. <see cref="Describe"/> turns a call into the sentence
/// the member sees on the consent card and in the chat, so they know exactly what will happen.
/// </summary>
public sealed record DeviceTool(
    string Name,
    string Description,
    string InputSchemaJson,
    bool ChangesState,
    Func<JsonElement, string> Describe,
    Func<JsonElement, Task<string>> RunAsync);
