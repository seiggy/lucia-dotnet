using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform;

namespace LuciaMemberApp.Services;

/// <summary>
/// The system tray icon. While it's enabled, minimizing or closing the window hides it to the tray
/// and the app keeps running, so automations and the member's other devices can still use this
/// computer. Quit from the tray menu, or shutting down Windows, ends the app as usual.
/// </summary>
public sealed class TrayHost
{
    private readonly Window _window;
    private readonly TrayIcon _icon;
    private bool _quitting;

    public TrayHost(Application app, Window window, bool enabled)
    {
        _window = window;
        var open = new NativeMenuItem("Open Lucia");
        open.Click += (_, _) => Show();
        var quit = new NativeMenuItem("Quit Lucia");
        quit.Click += (_, _) => Quit(app);
        _icon = new TrayIcon
        {
            Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://LuciaMemberApp/Assets/lucia.ico"))),
            ToolTipText = "Lucia",
            Menu = [open, new NativeMenuItemSeparator(), quit],
            IsVisible = enabled,
        };
        _icon.Clicked += (_, _) => Show();
        TrayIcon.SetIcons(app, [_icon]);

        window.Closing += (_, e) =>
        {
            // Only the member closing the window goes to the tray; a sign-out or system shutdown still closes.
            if (Enabled && !_quitting && e.CloseReason == WindowCloseReason.WindowClosing)
            {
                e.Cancel = true;
                window.Hide();
            }
        };
        window.PropertyChanged += (_, e) =>
        {
            if (Enabled && e.Property == Window.WindowStateProperty && window.WindowState == WindowState.Minimized)
            {
                window.Hide();
            }
        };
    }

    public bool Enabled
    {
        get => _icon.IsVisible;
        set => _icon.IsVisible = value;
    }

    public void Show()
    {
        _window.Show();
        if (_window.WindowState == WindowState.Minimized)
        {
            _window.WindowState = WindowState.Normal;
        }
        _window.Activate();
    }

    private void Quit(Application app)
    {
        _quitting = true;
        (app.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.Shutdown();
    }
}
