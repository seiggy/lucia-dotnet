using System.Diagnostics;
using LuciaMemberApp.Services.Shells;

namespace LuciaMemberApp.Services.DeviceTools.Skills;

/// <summary>
/// Runs a script from a skill's folder, after the member allowed it. PowerShell, shell, and batch
/// scripts run in the member's chosen shell when it can run them; Python and Node scripts run
/// with their interpreters. Scripts run in the skill's folder with the member's own access.
/// </summary>
public static class SkillScriptRunner
{
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(2);

    public static Task<string> RunAsync(Skill skill, string script, IReadOnlyList<string> args, ShellChoice shells)
    {
        var path = SkillCatalog.Resolve(skill, script);
        if (path is null || !File.Exists(path))
        {
            throw new InvalidOperationException($"\"{script}\" isn't a file in the {skill.Name} skill.");
        }

        var extension = Path.GetExtension(path).ToLowerInvariant();
        ProcessStartInfo start;
        if (extension is ".py" or ".js" or ".mjs")
        {
            start = new ProcessStartInfo(extension == ".py" ? (OperatingSystem.IsWindows() ? "python" : "python3") : "node")
            {
                WorkingDirectory = skill.Folder,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                RedirectStandardInput = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            foreach (var arg in args.Prepend(path))
            {
                start.ArgumentList.Add(arg);
            }
        }
        else
        {
            var shell = shells.ForScript(extension)
                ?? throw new InvalidOperationException($"No shell on this computer can run {extension} files.");
            start = CommandShellLauncher.ForScript(shell, path, args, skill.Folder);
        }
        return ProcessRunner.RunAsync(start, Timeout);
    }
}
