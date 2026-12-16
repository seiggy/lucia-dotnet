using System.Diagnostics;

namespace LuciaMemberApp.Services.Shells;

/// <summary>
/// Finds the shells on this device. Windows: every PowerShell 7+ install, Windows PowerShell,
/// Command Prompt, WSL, and Git Bash. macOS and Linux: the shells in /etc/shells that exist.
/// The default is the newest PowerShell on Windows and bash elsewhere.
/// </summary>
public static class CommandShellDetector
{
    public static IReadOnlyList<CommandShell> Detect() => OperatingSystem.IsWindows() ? DetectWindows() : DetectUnix();

    public static CommandShell? DefaultFrom(IReadOnlyList<CommandShell> shells) => OperatingSystem.IsWindows()
        ? shells.Where(s => s.RunsPowerShell).OrderByDescending(s => s.Version).FirstOrDefault() ?? shells.FirstOrDefault()
        : shells.FirstOrDefault(s => s.Id == "bash") ?? shells.FirstOrDefault();

    private static List<CommandShell> DetectWindows()
    {
        var shells = new List<CommandShell>();
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var pwshPaths = new[] { Path.Combine(programFiles, "PowerShell") }
            .Where(Directory.Exists)
            .SelectMany(root => Directory.EnumerateDirectories(root).Select(d => Path.Combine(d, "pwsh.exe")))
            .Concat(OnPath("pwsh.exe"))
            .Where(File.Exists)
            .Select(Path.GetFullPath)
            .Distinct(StringComparer.OrdinalIgnoreCase);
        foreach (var path in pwshPaths)
        {
            var version = VersionOf(path);
            if (version is null)
            {
                continue;
            }
            var id = $"pwsh-{version.Major}.{version.Minor}";
            if (shells.All(s => s.Id != id))
            {
                shells.Add(new CommandShell(id, $"PowerShell {version.Major}.{version.Minor}", "powershell", path, version));
            }
        }

        var system = Environment.SystemDirectory;
        AddIfExists(shells, "powershell", "Windows PowerShell", "powershell", Path.Combine(system, "WindowsPowerShell", "v1.0", "powershell.exe"));
        AddIfExists(shells, "cmd", "Command Prompt", "cmd", Path.Combine(system, "cmd.exe"));
        AddIfExists(shells, "wsl", "WSL (bash)", "wsl", Path.Combine(system, "wsl.exe"));
        AddIfExists(shells, "gitbash", "Git Bash", "posix", Path.Combine(programFiles, "Git", "bin", "bash.exe"));
        return [.. shells.OrderBy(s => s.RunsPowerShell ? 0 : 1).ThenByDescending(s => s.Version)];
    }

    private static List<CommandShell> DetectUnix()
    {
        var listed = File.Exists("/etc/shells")
            ? File.ReadAllLines("/etc/shells").Select(l => l.Trim()).Where(l => l.StartsWith('/'))
            : [];
        var shells = new List<CommandShell>();
        foreach (var path in listed.Concat(["/bin/bash", "/bin/zsh", "/bin/sh"]).Concat(OnPath("pwsh")).Where(File.Exists))
        {
            var name = Path.GetFileName(path);
            if (shells.Any(s => s.Id == name))
            {
                continue;
            }
            var (title, kind) = name switch
            {
                "bash" => ("bash", "posix"),
                "zsh" => ("zsh", "posix"),
                "sh" or "dash" => ("sh", "posix"),
                "fish" => ("fish", "fish"),
                "pwsh" => ("PowerShell", "powershell"),
                _ => (null, null),
            };
            if (title is not null)
            {
                shells.Add(new CommandShell(name, title, kind!, path, null));
            }
        }
        return shells;
    }

    private static void AddIfExists(List<CommandShell> shells, string id, string name, string kind, string path)
    {
        if (File.Exists(path))
        {
            shells.Add(new CommandShell(id, name, kind, path, kind == "powershell" ? new Version(5, 1) : null));
        }
    }

    private static IEnumerable<string> OnPath(string file) =>
        (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            // The Store's app-execution aliases aren't real executables.
            .Where(dir => !dir.Contains("WindowsApps", StringComparison.OrdinalIgnoreCase))
            .Select(dir => Path.Combine(dir, file));

    private static Version? VersionOf(string path)
    {
        try
        {
            var info = FileVersionInfo.GetVersionInfo(path);
            return new Version(info.ProductMajorPart, info.ProductMinorPart, info.ProductBuildPart);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }
}
