using System.Collections.ObjectModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.Input;
using LuciaMemberApp.Services.DeviceTools.Mcp;
using LuciaMemberApp.Services.DeviceTools.Skills;

namespace LuciaMemberApp.ViewModels;

/// <summary>
/// What Lucia can use on this computer besides computer use: MCP servers (imported from VS Code,
/// Claude Desktop, and Copilot CLI, or added to Lucia's own mcp.json), Agent Skills, and the
/// in-app browser's WebMCP tools.
/// </summary>
public partial class ToolsViewModel(ShellViewModel shell) : PageViewModel(shell)
{
    public override string Title => "Tools";

    public override string Description => "MCP servers, skills, and web pages Lucia can use on this computer. Anything that changes something asks you first.";

    public override string IconKey => "IconWrench";

    public ObservableCollection<McpServerViewModel> Servers { get; } = [];

    public ObservableCollection<Skill> Skills { get; } = [];

    public bool HasServers => Servers.Count > 0;

    public bool HasSkills => Skills.Count > 0;

    public string SkillFolders => string.Join("  ·  ", SkillCatalog.Folders);

    public string ConfigFiles => string.Join("\n", McpConfigSources.Files.Select(f => $"{f.Source}: {f.Path}"));

    protected override Task LoadAsync()
    {
        Shell.Mcp.Reload();
        Servers.Clear();
        foreach (var server in Shell.Mcp.Servers.OrderBy(s => s.Problem is not null).ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase))
        {
            Servers.Add(new McpServerViewModel(Shell.Mcp, server));
        }
        Skills.Clear();
        foreach (var skill in SkillCatalog.Load())
        {
            Skills.Add(skill);
        }
        OnPropertyChanged(nameof(HasServers));
        OnPropertyChanged(nameof(HasSkills));
        return Task.CompletedTask;
    }

    [RelayCommand]
    private void OpenMcpConfig()
    {
        var file = McpConfigSources.OwnFile;
        if (!File.Exists(file))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, """
                {
                  "servers": {
                  }
                }
                """);
        }
        Process.Start(new ProcessStartInfo(file) { UseShellExecute = true });
    }

    [RelayCommand]
    private void OpenSkillsFolder()
    {
        var folder = SkillCatalog.Folders[0];
        Directory.CreateDirectory(folder);
        Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true });
    }

    [RelayCommand]
    private void OpenBrowser() => Shell.IsBrowserOpen = true;
}
