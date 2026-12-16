using Avalonia.Controls;

namespace LuciaMemberApp.Views;

public partial class AutomationsView : UserControl
{
    private const double NarrowWidth = 760;
    private const double TightWidth = 560;

    public AutomationsView()
    {
        InitializeComponent();
        // The form folds by the space it actually has, not the window, since the rail takes its share.
        Root.SizeChanged += (_, e) =>
        {
            Root.Classes.Set("narrow", e.NewSize.Width < NarrowWidth);
            Root.Classes.Set("tight", e.NewSize.Width < TightWidth);
        };
    }
}
