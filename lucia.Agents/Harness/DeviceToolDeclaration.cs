using System.Text.Json;

namespace lucia.Agents.Harness;

/// <summary>
/// A tool a member's device offers for one run: its name, what it does, and its argument schema.
/// The device decides what it offers; the server decides what the model may call.
/// </summary>
public sealed record DeviceToolDeclaration(string Name, string Description, JsonElement InputSchema);
