namespace LuciaMemberApp.Services.Sandbox;

/// <summary>
/// The code sandboxes this device can use, and the one the member chose. The choice is saved in
/// settings; with none saved, the first available wins in this order: Hyperlight in the app, a
/// container, mcp-server-hyperlight, then the Lucia server. "server" means the device offers no
/// sandbox and the assistant uses the server's; "off" means no sandbox at all.
/// </summary>
public sealed class SandboxChoice(AppSettings settings)
{
    public const string ServerId = "server";
    public const string OffId = "off";

    private readonly InProcessHyperlightSandbox _inProcess = new();
    private readonly McpHyperlightSandbox _mcp = new();
    private ContainerHyperlightSandbox? _container;

    public bool ServerAvailable { get; set; }

    public bool Detected { get; private set; }

    public IReadOnlyList<ICodeSandbox> Available { get; private set; } = [];

    public async Task DetectAsync()
    {
        var available = new List<ICodeSandbox>();
        if (InProcessHyperlightSandbox.IsSupported)
        {
            available.Add(_inProcess);
        }
        if (await ContainerHyperlightSandbox.DetectRuntimeAsync() is { } runtime)
        {
            _container ??= new ContainerHyperlightSandbox(runtime);
            available.Add(_container);
        }
        if (McpHyperlightSandbox.IsSupported)
        {
            available.Add(_mcp);
        }
        Available = available;
        Detected = true;
    }

    /// <summary>The chosen id after falling back to what's available.</summary>
    public string CurrentId => settings.Sandbox switch
    {
        OffId => OffId,
        ServerId when ServerAvailable => ServerId,
        { } id when Available.Any(s => s.Id == id) => id,
        _ => Available.FirstOrDefault()?.Id ?? (ServerAvailable ? ServerId : OffId),
    };

    /// <summary>The sandbox on this device Lucia uses, or null for the server's or none.</summary>
    public ICodeSandbox? Current => Available.FirstOrDefault(s => s.Id == CurrentId);

    public void Choose(string id)
    {
        settings.Sandbox = id;
        settings.Save();
    }

    public ValueTask DisposeAsync() => _mcp.DisposeAsync();
}
