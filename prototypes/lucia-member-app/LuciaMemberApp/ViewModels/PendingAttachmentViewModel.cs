using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using LuciaMemberApp.Models;
using LuciaMemberApp.Services;

namespace LuciaMemberApp.ViewModels;

/// <summary>
/// A file attached to the message being written. It uploads as soon as it's added, so sending
/// only waits for whatever is still on its way.
/// </summary>
public sealed partial class PendingAttachmentViewModel : ViewModelBase
{
    private readonly CancellationTokenSource _cancel = new();

    public PendingAttachmentViewModel(string name, long size, Bitmap? thumbnail)
    {
        Name = name;
        Size = size;
        Thumbnail = thumbnail;
        Upload = Task.CompletedTask;
    }

    public string Name { get; }

    public long Size { get; }

    public string SizeText => AttachmentPreparation.SizeText(Size);

    public Bitmap? Thumbnail { get; }

    public bool HasThumbnail => Thumbnail is not null;

    public string? Id { get; private set; }

    public Task Upload { get; private set; }

    [ObservableProperty]
    private double _progress;

    [ObservableProperty]
    private bool _isUploading = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? _error;

    public bool HasError => Error is not null;

    public string Status => HasError ? Error! : IsUploading ? $"{Progress:P0}" : SizeText;

    partial void OnProgressChanged(double value) => OnPropertyChanged(nameof(Status));

    partial void OnIsUploadingChanged(bool value) => OnPropertyChanged(nameof(Status));

    partial void OnErrorChanged(string? value) => OnPropertyChanged(nameof(Status));

    public void Start(Func<IProgress<double>, CancellationToken, Task<AttachmentInfo>> upload) => Upload = RunAsync(upload);

    public void Cancel() => _cancel.Cancel();

    private async Task RunAsync(Func<IProgress<double>, CancellationToken, Task<AttachmentInfo>> upload)
    {
        try
        {
            Id = (await upload(new Progress<double>(p => Progress = p), _cancel.Token)).Id;
        }
        catch (OperationCanceledException)
        {
            // Removed before it finished.
        }
        catch (Exception ex) when (ex is LuciaApiException or LuciaAuthException or HttpRequestException or IOException or UnauthorizedAccessException)
        {
            Error = ex is LuciaApiException ? ex.Message : $"Couldn't upload: {ex.Message}";
        }
        finally
        {
            IsUploading = false;
        }
    }
}
