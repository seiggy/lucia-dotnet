using System.Text.Json;
using CommunityToolkit.Mvvm.Input;

namespace LuciaMemberApp.ViewModels;

/// <summary>
/// The member's yes or no for one state-changing device action. Each approval covers one call.
/// </summary>
public sealed partial class ConsentViewModel(string action, JsonElement arguments)
{
    private readonly TaskCompletionSource<bool> _answer = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public string Action { get; } = action;

    public string Details { get; } = JsonSerializer.Serialize(arguments, new JsonSerializerOptions { WriteIndented = false });

    public Task<bool> Answer => _answer.Task;

    [RelayCommand]
    public void Allow() => _answer.TrySetResult(true);

    [RelayCommand]
    public void Deny() => _answer.TrySetResult(false);
}
