namespace LuciaMemberApp.ViewModels;

/// <summary>One choice in Settings → Code sandbox.</summary>
public sealed record SandboxOptionViewModel(string Id, string Name, string Detail)
{
    public override string ToString() => Name;
}
