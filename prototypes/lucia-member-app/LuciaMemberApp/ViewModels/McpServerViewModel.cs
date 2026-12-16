using CommunityToolkit.Mvvm.ComponentModel;
using LuciaMemberApp.Services.DeviceTools.Mcp;

namespace LuciaMemberApp.ViewModels;

/// <summary>One MCP server on the Tools page, with the member's on/off switch.</summary>
public partial class McpServerViewModel(McpHub hub, McpServerEntry server) : ViewModelBase
{
    public McpServerEntry Server { get; } = server;

    public bool CanEnable => Server.Problem is null;

    public string Status => hub.StatusOf(Server);

    public bool HasProblem => Server.Problem is not null;

    [ObservableProperty]
    private bool _isEnabled = hub.Enabled.Contains(server.Key) && server.Problem is null;

    async partial void OnIsEnabledChanged(bool value)
    {
        await hub.SetEnabledAsync(Server, value);
        OnPropertyChanged(nameof(Status));
    }

    public void Refresh() => OnPropertyChanged(nameof(Status));
}
