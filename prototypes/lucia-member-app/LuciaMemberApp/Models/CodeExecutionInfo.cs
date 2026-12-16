namespace LuciaMemberApp.Models;

/// <summary>
/// What an administrator lets this member run: code directly on their devices (a shell and skill
/// scripts), and which domains the sandbox may reach. ServerSandbox says the Lucia server has one.
/// </summary>
public sealed record CodeExecutionInfo(bool HostAllowed, List<string> SandboxAllowedDomains, bool ServerSandbox);
