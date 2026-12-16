using LuciaMemberApp.Services.Shells;

namespace LuciaMemberApp.ViewModels;

/// <summary>One choice in Settings → Shell.</summary>
public sealed class ShellOptionViewModel(CommandShell? shell, bool isDefault)
{
    public string Id { get; } = shell?.Id ?? CommandShell.NoneId;

    public string Name { get; } = shell is null ? "No shell" : isDefault ? $"{shell.Name} (default)" : shell.Name;

    public string Detail { get; } = shell?.Detail ?? "Lucia can't run commands. Skill scripts still ask before each run.";

    public override string ToString() => Name;
}
