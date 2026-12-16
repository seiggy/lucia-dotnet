using System.Collections.Specialized;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using LuciaMemberApp.ViewModels;

namespace LuciaMemberApp.Views;

public partial class PhoneConversationView : UserControl
{
    private ConversationViewModel? _subscribed;

    public PhoneConversationView()
    {
        InitializeComponent();
#if IOS
        CameraRow.IsVisible = LuciaMemberApp.Platforms.iOS.PhoneCamera.IsAvailable;
#else
        // The camera is iPhone-only; the Windows preview has none.
        CameraRow.IsVisible = false;
#endif
        DataContextChanged += (_, _) =>
        {
            if (_subscribed is not null)
            {
                _subscribed.Messages.CollectionChanged -= ScrollToLatest;
            }
            _subscribed = DataContext as ConversationViewModel;
            if (_subscribed is not null)
            {
                _subscribed.Messages.CollectionChanged += ScrollToLatest;
                ScrollToLatest(null, null!);
            }
        };
    }

    // A tap on a menu row picks it (the list's binding) and closes the menu, like an iOS menu.
    private void OnPicked(object? sender, TappedEventArgs e)
    {
        if (sender is ListBox { Tag: Button button })
        {
            button.Flyout?.Hide();
        }
    }

    private ConversationViewModel? Chat => DataContext as ConversationViewModel;

    private Task PickAsync(IReadOnlyList<FilePickerFileType>? types) => PickWithAsync(new FilePickerOpenOptions { Title = "Attach", AllowMultiple = true, FileTypeFilter = types });

    private async Task PickWithAsync(FilePickerOpenOptions options)
    {
        AttachButton.Flyout?.Hide();
        if (TopLevel.GetTopLevel(this)?.StorageProvider is { CanOpen: true } storage && Chat is { } chat)
        {
            await chat.AddFilesAsync(await storage.OpenFilePickerAsync(options));
        }
    }

    private async void OnAttachPhotos(object? sender, RoutedEventArgs e) => await PickAsync([FilePickerFileTypes.ImageAll]);

    private async void OnAttachFiles(object? sender, RoutedEventArgs e) => await PickAsync(null);

    private async void OnTakePhoto(object? sender, RoutedEventArgs e)
    {
        AttachButton.Flyout?.Hide();
#if IOS
        if (await LuciaMemberApp.Platforms.iOS.PhoneCamera.TakePhotoAsync() is { } jpeg && Chat is { } chat)
        {
            chat.AddBytes($"Photo {DateTime.Now:yyyy-MM-dd HHmmss}.jpg", jpeg);
        }
#else
        await Task.CompletedTask;
#endif
    }

    private void ScrollToLatest(object? sender, NotifyCollectionChangedEventArgs e) =>
        Dispatcher.UIThread.Post(() => Transcript.ScrollToEnd(), DispatcherPriority.Background);
}
