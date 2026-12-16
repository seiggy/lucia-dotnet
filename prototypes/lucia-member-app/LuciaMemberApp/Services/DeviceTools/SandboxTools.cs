using System.Text.Json;
using LuciaMemberApp.Services.Sandbox;

namespace LuciaMemberApp.Services.DeviceTools;

/// <summary>
/// RunPython in the code sandbox chosen in Settings. It runs without asking: the sandbox can't
/// reach this computer's files, and only reaches domains an administrator allowed.
/// </summary>
public static class SandboxTools
{
    public static IReadOnlyList<DeviceTool> Create(ICodeSandbox? sandbox, Func<IReadOnlyList<string>> allowedDomains)
    {
        if (sandbox is null)
        {
            return [];
        }

        var domains = allowedDomains();
        var network = domains.Count == 0 || sandbox.Id == "hyperlight-mcp"
            ? "It has no network."
            : $"It can reach only these domains: {string.Join(", ", domains)}.";
        return
        [
            new DeviceTool("RunPython",
                $"Runs a Python program in an isolated sandbox ({sandbox.Name}) on the user's computer and returns the exit code and output. " +
                $"{sandbox.Capabilities} It can't see the computer's files. {network} Print what you want to see. Use it for calculations, data work, and checking answers.",
                """{"type":"object","properties":{"code":{"type":"string","description":"A complete Python 3 program."}},"required":["code"]}""", false,
                _ => "Ran Python in the sandbox",
                args => sandbox.RunPythonAsync(
                    args.TryGetProperty("code", out var code) && code.ValueKind == JsonValueKind.String ? code.GetString()! : throw new KeyNotFoundException("code"),
                    domains,
                    CancellationToken.None)),
        ];
    }
}
