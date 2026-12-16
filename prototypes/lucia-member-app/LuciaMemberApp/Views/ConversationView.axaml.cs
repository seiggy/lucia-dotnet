using System.Collections.Specialized;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using LuciaMemberApp.Controls;
using LuciaMemberApp.ViewModels;

namespace LuciaMemberApp.Views;

public partial class ConversationView : UserControl
{
    private ConversationViewModel? _subscribed;

    public ConversationView()
    {
        InitializeComponent();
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
                Composer.Focus();
            }
        };
        // Tunnel so Enter and the shortcuts are ours before the text box inserts anything.
        Composer.AddHandler(KeyDownEvent, OnComposerKeyDown, RoutingStrategies.Tunnel);
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DragLeaveEvent, (_, _) => DropHint.IsVisible = false);
        AddHandler(DragDrop.DropEvent, OnDrop);
        Chips.LayoutUpdated += (_, _) => FitControls();
    }

    private const double GlyphWidth = 32;
    private readonly Dictionary<Control, double> _labelledWidths = [];

    // Chips keep their labels while they fit. When they don't, the least important become glyphs
    // first (Automate, reasoning, page, device, model, then agent), and labels return as room comes back.
    private void FitControls()
    {
        var available = ChipArea.Bounds.Width;
        if (available <= 0)
        {
            return;
        }
        Control[] byImportance = [AgentChip, ModelChip, TargetChip, PageChip, ReasoningChip, AutomateChip];
        var visible = byImportance.Where(c => c.IsVisible).ToList();
        foreach (var chip in visible.Where(c => !c.Classes.Contains("compact")))
        {
            _labelledWidths[chip] = chip.DesiredSize.Width;
        }
        var total = visible.Sum(c => _labelledWidths.GetValueOrDefault(c, GlyphWidth)) + Chips.Spacing * Math.Max(0, visible.Count - 1);
        var compact = new HashSet<Control>();
        for (var i = visible.Count - 1; i >= 0 && total > available + 0.5; i--)
        {
            compact.Add(visible[i]);
            total -= _labelledWidths.GetValueOrDefault(visible[i], GlyphWidth) - GlyphWidth;
        }
        foreach (var chip in byImportance)
        {
            chip.Classes.Set("compact", compact.Contains(chip));
        }
    }
    // A click on a menu row picks it (the list's binding) and closes the menu.
    private void OnPicked(object? sender, TappedEventArgs e)
    {
        if (sender is ListBox { Tag: Button button })
        {
            button.Flyout?.Hide();
        }
    }

    private ConversationViewModel? Chat => DataContext as ConversationViewModel;

    // Enter sends and Shift+Enter starts a new line; Ctrl+B, I, E, and K format; Ctrl+V attaches pasted files and images.
    private void OnComposerKeyDown(object? sender, KeyEventArgs e)
    {
        if (Chat is not { } chat)
        {
            return;
        }
        if (e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.None)
        {
            e.Handled = true;
            if (chat.SendCommand.CanExecute(null))
            {
                chat.SendCommand.Execute(null);
            }
            return;
        }
        if (e.KeyModifiers is not (KeyModifiers.Control or KeyModifiers.Meta))
        {
            return;
        }
        var action = e.Key switch
        {
            Key.B => "bold",
            Key.I => "italic",
            Key.E => "code",
            Key.K => "link",
            _ => null,
        };
        if (action is not null)
        {
            e.Handled = true;
            MarkdownEditing.Apply(Composer, action);
        }
        else if (e.Key == Key.V)
        {
            e.Handled = true;
            _ = PasteAsync(chat);
        }
    }

    private async Task PasteAsync(ConversationViewModel chat)
    {
        if (TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard)
        {
            return;
        }
        if (await clipboard.TryGetFilesAsync() is { Length: > 0 } files)
        {
            await chat.AddFilesAsync(files);
        }
        else if (await clipboard.TryGetBitmapAsync() is { } bitmap)
        {
            chat.AddBitmap(bitmap, $"Pasted image {DateTime.Now:HHmmss}.png");
        }
        else if (await clipboard.TryGetTextAsync() is { Length: > 0 } text)
        {
            MarkdownEditing.Insert(Composer, text);
        }
    }

    private void OnFormat(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { Tag: string action })
        {
            MarkdownEditing.Apply(Composer, action);
            Composer.Focus();
        }
    }

    private async void OnAttach(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this)?.StorageProvider is not { CanOpen: true } storage || Chat is not { } chat)
        {
            return;
        }
        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Attach files", AllowMultiple = true });
        await chat.AddFilesAsync(files);
    }

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        var files = e.DataTransfer.Contains(DataFormat.File);
        e.DragEffects = files ? DragDropEffects.Copy : DragDropEffects.None;
        DropHint.IsVisible = files;
    }

    private async void OnDrop(object? sender, DragEventArgs e)
    {
        DropHint.IsVisible = false;
        if (Chat is { } chat && e.DataTransfer.TryGetFiles() is { Length: > 0 } files)
        {
            await chat.AddFilesAsync(files);
        }
    }

    private void ScrollToLatest(object? sender, NotifyCollectionChangedEventArgs e) =>
        Dispatcher.UIThread.Post(() => Transcript.ScrollToEnd(), DispatcherPriority.Background);
}
