using System.Collections.Specialized;
using Avalonia.Controls;
using Avalonia.Threading;
using LuciaMemberApp.ViewModels;

namespace LuciaMemberApp.Views;

public partial class MeetingsView : UserControl
{
    private MeetingsViewModel? _subscribed;

    public MeetingsView()
    {
        InitializeComponent();
        // Dragging or clicking the scrubber seeks once the pointer lets go.
        Scrubber.AddHandler(PointerReleasedEvent, (_, _) =>
        {
            if (Scrubber.DataContext is MeetingDetailViewModel meeting)
            {
                meeting.SeekCommand.Execute(Scrubber.Value);
            }
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel | Avalonia.Interactivity.RoutingStrategies.Bubble, handledEventsToo: true);
        DataContextChanged += (_, _) =>
        {
            if (_subscribed is not null)
            {
                _subscribed.LiveLines.CollectionChanged -= ScrollToLatest;
            }
            _subscribed = DataContext as MeetingsViewModel;
            if (_subscribed is not null)
            {
                _subscribed.LiveLines.CollectionChanged += ScrollToLatest;
            }
        };
    }

    private void ScrollToLatest(object? sender, NotifyCollectionChangedEventArgs e) =>
        Dispatcher.UIThread.Post(() => LiveTranscript.ScrollToEnd(), DispatcherPriority.Background);
}
