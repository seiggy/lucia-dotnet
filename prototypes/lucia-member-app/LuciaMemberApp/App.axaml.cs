using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using LuciaMemberApp.ViewModels;
using LuciaMemberApp.Views;

namespace LuciaMemberApp;

public partial class App : Application
{
    /// <summary>iPhone 16 Pro: 402×874 points, Dynamic Island and home-indicator insets.</summary>
    private static readonly Size PhoneSize = new(402, 874);
    private static readonly Thickness PhoneSafeArea = new(0, 62, 0, 34);

    /// <summary>The tray icon on the desktop; null on the phone and in the phone preview.</summary>
    public LuciaMemberApp.Services.TrayHost? Tray { get; private set; }

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // A lucia://pair link passed on the command line pre-fills the pairing form.
            var pairingUri = desktop.Args?.FirstOrDefault(a => a.StartsWith("lucia://", StringComparison.OrdinalIgnoreCase));
            if (desktop.Args?.Contains("--phone") == true)
            {
                // Preview of the iPhone layout at the halo device's size, for work away from a Mac.
                LuciaMemberApp.Services.DeviceIdentity.UsePhonePreview();
                desktop.MainWindow = new Window
                {
                    Icon = new WindowIcon(Avalonia.Platform.AssetLoader.Open(new Uri("avares://LuciaMemberApp/Assets/lucia.ico"))),
                    Title = "Lucia — iPhone 16 Pro preview",
                    Width = PhoneSize.Width,
                    Height = PhoneSize.Height,
                    CanResize = false,
                    Content = new PhoneRootView { SimulatedSafeArea = PhoneSafeArea, DataContext = new MainViewModel(pairingUri) },
                };
            }
            else
            {
                var window = new MainWindow();
                window.DataContext = new MainViewModel(pairingUri) { Launcher = window.Launcher };
                desktop.MainWindow = window;
                Tray = new LuciaMemberApp.Services.TrayHost(this, window, LuciaMemberApp.Services.AppSettings.Load().MinimizeToTray);
            }
#if !IOS
            // Launched again: come to the front (out of the tray if hidden) and take any pairing link it was given.
            if (Program.Instance is { } instance && desktop.MainWindow is { } shown)
            {
                instance.Activated += args => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                {
                    if (Tray is { } tray)
                    {
                        tray.Show();
                    }
                    else
                    {
                        shown.Show();
                        shown.WindowState = shown.WindowState == WindowState.Minimized ? WindowState.Normal : shown.WindowState;
                        shown.Activate();
                    }
                    if (args.FirstOrDefault(a => a.StartsWith("lucia://", StringComparison.OrdinalIgnoreCase)) is { } link
                        && shown.DataContext is MainViewModel main)
                    {
                        main.OfferPairing(link);
                    }
                });
            }
#endif
        }
        else if (ApplicationLifetime is ISingleViewApplicationLifetime phone)
        {
            var main = new MainViewModel();
            phone.MainView = new PhoneRootView { DataContext = main };
            // The Camera app or a tapped link opens lucia://pair?... and the sign-in form fills itself in.
            if (this.TryGetFeature<IActivatableLifetime>() is { } activatable)
            {
                activatable.Activated += (_, args) =>
                {
                    if (args is ProtocolActivatedEventArgs { Uri.Scheme: "lucia" } link)
                    {
                        main.OfferPairing(link.Uri.ToString());
                    }
                };
            }
        }

        base.OnFrameworkInitializationCompleted();
    }
}
