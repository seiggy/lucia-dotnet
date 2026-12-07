using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using LuciaMemberApp.ViewModels;
using LuciaMemberApp.Views;

namespace LuciaMemberApp;

public partial class App : Application
{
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
            var window = new MainWindow();
            window.DataContext = new MainViewModel(pairingUri) { Launcher = window.Launcher };
            desktop.MainWindow = window;
        }

        base.OnFrameworkInitializationCompleted();
    }
}
