using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using LuciaMemberApp.ViewModels;

namespace LuciaMemberApp.Views;

public partial class ShellView : UserControl
{
    private const double DefaultBrowserWidth = 560;
    private const double MinBrowserWidth = 360;
    // The rail plus enough room for a usable chat beside the browser.
    private const double ReservedWidth = 272 + 420;
    private const double KeyStep = 24;

    public ShellView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is ShellViewModel shell)
            {
                shell.Web.Attach(Browser);
                SetBrowserWidth(shell.AppSettings.BrowserWidth ?? DefaultBrowserWidth, save: false);
            }
        };
        BrowserResizer.DragDelta += (_, e) => SetBrowserWidth(BrowserPanel.Width - e.Vector.X, save: false);
        BrowserResizer.DragCompleted += (_, _) => SetBrowserWidth(BrowserPanel.Width, save: true);
        // A Thumb turns off gesture recognition when pressed, so a double-click is read from the press itself.
        BrowserResizer.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (e.ClickCount == 2)
            {
                SetBrowserWidth(DefaultBrowserWidth, save: true);
            }
        }, RoutingStrategies.Tunnel);
        BrowserResizer.KeyDown += (_, e) =>
        {
            var step = e.Key switch { Key.Left => KeyStep, Key.Right => -KeyStep, _ => 0 };
            if (step != 0)
            {
                e.Handled = true;
                SetBrowserWidth(BrowserPanel.Width + step, save: true);
            }
        };
        // A smaller window keeps the chat usable; the saved width comes back when there's room again.
        SizeChanged += (_, _) => SetBrowserWidth(Shell?.AppSettings.BrowserWidth ?? BrowserPanel.Width, save: false);
    }

    private ShellViewModel? Shell => DataContext as ShellViewModel;

    private void SetBrowserWidth(double width, bool save)
    {
        var max = Bounds.Width > 0 ? Math.Max(MinBrowserWidth, Bounds.Width - ReservedWidth) : double.MaxValue;
        BrowserPanel.Width = Math.Clamp(width, MinBrowserWidth, max);
        if (save && Shell is { } shell)
        {
            shell.AppSettings.BrowserWidth = BrowserPanel.Width;
            shell.AppSettings.Save();
        }
    }
}
