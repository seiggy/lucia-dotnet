using System.Text.Json;
using LuciaMemberApp.Services.Shells;

namespace LuciaMemberApp.Services.DeviceTools;

/// <summary>
/// Lucia's command line on this device, in the shell the member chose in Settings. Every command
/// asks first and shows the exact command line. Commands run as the member with a two-minute limit.
/// </summary>
public static class ShellTools
{
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(2);

    public static IReadOnlyList<DeviceTool> Create(ShellChoice shells)
    {
        if (shells.Current is not { } shell)
        {
            return [];
        }

        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return
        [
            new DeviceTool("RunShellCommand",
                $"Runs a command in {shell.Name} on this computer and returns its exit code and output. Write commands in {shell.Language}. " +
                $"It isn't interactive: nothing can be typed in, so use non-interactive flags. The working directory defaults to {home}. The user approves every command.",
                """{"type":"object","properties":{"command":{"type":"string"},"workingDirectory":{"type":"string"}},"required":["command"]}""", true,
                args => $"Run in {shell.Name}: {Str(args, "command")}",
                args =>
                {
                    var directory = args.TryGetProperty("workingDirectory", out var d) && d.ValueKind == JsonValueKind.String && d.GetString() is { Length: > 0 } dir
                        ? Environment.ExpandEnvironmentVariables(dir)
                        : home;
                    if (!Directory.Exists(directory))
                    {
                        throw new InvalidOperationException($"The folder {directory} doesn't exist.");
                    }
                    return ProcessRunner.RunAsync(CommandShellLauncher.ForCommand(shell, Str(args, "command"), directory), Timeout);
                }),
        ];
    }

    private static string Str(JsonElement args, string name) =>
        args.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : throw new KeyNotFoundException(name);
}
