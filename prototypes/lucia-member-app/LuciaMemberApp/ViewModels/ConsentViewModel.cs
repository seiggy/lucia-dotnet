using System.Text.Json;
using CommunityToolkit.Mvvm.Input;

namespace LuciaMemberApp.ViewModels;

/// <summary>
/// The member's yes or no for one state-changing device action. Each approval covers one call.
/// </summary>
public sealed partial class ConsentViewModel(string action, JsonElement arguments, string? where = null)
{
    private readonly TaskCompletionSource<bool> _answer = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public string Action { get; } = action;

    /// <summary>Where it will happen: this computer or phone, or another of the member's devices.</summary>
    public string Title { get; } = $"Lucia wants to do this {where ?? (OperatingSystem.IsIOS() ? "on this iPhone" : "on your computer")}";

    public string Details { get; } = JsonSerializer.Serialize(arguments, new JsonSerializerOptions { WriteIndented = false });

    public Task<bool> Answer => _answer.Task;

    [RelayCommand]
    public void Allow() => _answer.TrySetResult(true);

    [RelayCommand]
    public void Deny() => _answer.TrySetResult(false);
}
