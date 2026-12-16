namespace LuciaMemberApp.Services.Shells;

/// <summary>
/// The shells on this device and the one the member chose for Lucia. Skill scripts follow the
/// choice when it can run them, and otherwise use the best detected shell for the file type.
/// </summary>
public sealed class ShellChoice(AppSettings settings)
{
    public IReadOnlyList<CommandShell> Detected { get; } = CommandShellDetector.Detect();

    /// <summary>The shell for Lucia's shell tool, or null when the member turned it off or none was found.</summary>
    public CommandShell? Current => settings.Shell switch
    {
        CommandShell.NoneId => null,
        null => CommandShellDetector.DefaultFrom(Detected),
        var id => Detected.FirstOrDefault(s => s.Id == id) ?? CommandShellDetector.DefaultFrom(Detected),
    };

    public void Choose(string id)
    {
        settings.Shell = id;
        settings.Save();
    }

    public CommandShell? ForScript(string extension)
    {
        var current = Current;
        return extension.ToLowerInvariant() switch
        {
            ".ps1" => current is { RunsPowerShell: true } ? current : Detected.Where(s => s.RunsPowerShell).OrderByDescending(s => s.Version).FirstOrDefault(),
            ".sh" => current is { RunsPosix: true } ? current : Detected.FirstOrDefault(s => s.RunsPosix),
            ".cmd" or ".bat" => Detected.FirstOrDefault(s => s.Kind == "cmd"),
            _ => null,
        };
    }
}
