using System.Diagnostics;

namespace LuciaMemberApp.Services.Shells;

/// <summary>How to hand a command line or a script file to each kind of shell.</summary>
public static class CommandShellLauncher
{
    public static ProcessStartInfo ForCommand(CommandShell shell, string command, string workingDirectory) =>
        Start(shell, workingDirectory, shell.Kind switch
        {
            "powershell" => ["-NoProfile", "-NonInteractive", "-Command", command],
            "cmd" => ["/d", "/c", command],
            "wsl" => ["--cd", workingDirectory, "-e", "bash", "-lc", command],
            "fish" => ["-c", command],
            _ => ["-lc", command],
        });

    public static ProcessStartInfo ForScript(CommandShell shell, string script, IEnumerable<string> args, string workingDirectory) =>
        Start(shell, workingDirectory, (shell.Kind switch
        {
            "powershell" => ["-NoProfile", "-NonInteractive", "-File", script],
            "cmd" => ["/d", "/c", script],
            "wsl" => ["--cd", workingDirectory, "-e", "bash", ToWslPath(script)],
            _ => new[] { script },
        }).Concat(args));

    // C:\Users\me\x.sh -> /mnt/c/Users/me/x.sh, WSL's default mount for Windows drives.
    public static string ToWslPath(string windowsPath) =>
        windowsPath.Length > 2 && windowsPath[1] == ':'
            ? $"/mnt/{char.ToLowerInvariant(windowsPath[0])}{windowsPath[2..].Replace('\\', '/')}"
            : windowsPath.Replace('\\', '/');

    private static ProcessStartInfo Start(CommandShell shell, string workingDirectory, IEnumerable<string> args)
    {
        var start = new ProcessStartInfo(shell.Path)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var arg in args)
        {
            start.ArgumentList.Add(arg);
        }
        return start;
    }
}
