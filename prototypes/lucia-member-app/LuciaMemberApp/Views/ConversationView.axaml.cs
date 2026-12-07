using System.Collections.Specialized;
using Avalonia.Controls;
using Avalonia.Threading;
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
    }

    private void ScrollToLatest(object? sender, NotifyCollectionChangedEventArgs e) =>
        Dispatcher.UIThread.Post(() => Transcript.ScrollToEnd(), DispatcherPriority.Background);
}
