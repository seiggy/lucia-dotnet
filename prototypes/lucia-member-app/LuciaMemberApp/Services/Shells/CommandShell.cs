namespace LuciaMemberApp.Services.Shells;

/// <summary>
/// A shell found on this device. <see cref="Kind"/> decides how commands and scripts are passed:
/// powershell, cmd, posix (bash, zsh, sh, Git Bash), fish, or wsl.
/// </summary>
public sealed record CommandShell(string Id, string Name, string Kind, string Path, Version? Version)
{
    public const string NoneId = "none";

    public string Detail => Version is null ? Path : $"{Version}  ·  {Path}";

    public bool RunsPowerShell => Kind == "powershell";

    public bool RunsPosix => Kind is "posix" or "wsl";

    public string Language => Kind switch
    {
        "powershell" => "PowerShell",
        "cmd" => "Windows Command Prompt (batch)",
        "wsl" => "bash inside WSL (Linux; Windows drives are under /mnt)",
        "fish" => "fish",
        _ => System.IO.Path.GetFileNameWithoutExtension(Path),
    };
}
