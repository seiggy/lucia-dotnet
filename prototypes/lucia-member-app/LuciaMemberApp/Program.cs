using Avalonia;
using System;

namespace LuciaMemberApp;

sealed class Program
{
    // Initialization code. Don't use any Avalonia, third-party APIs or any
    // SynchronizationContext-reliant code before AppMain is called: things aren't initialized
    // yet and stuff might break.
    [STAThread]
    public static void Main(string[] args)
    {
        // Velopack's install, update, and uninstall hooks run here and may exit before the UI starts.
        Velopack.VelopackApp.Build().Run();
        // A second launch brings the running copy forward instead of starting another.
        using var instance = LuciaMemberApp.Services.SingleInstance.TryClaim(args);
        if (instance is null)
        {
            return;
        }
        Instance = instance;
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    /// <summary>This copy's claim; the app listens on it for later launches.</summary>
    public static LuciaMemberApp.Services.SingleInstance? Instance { get; private set; }

    // Avalonia configuration, don't remove; also used by visual designer.
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
#if DEBUG
            .WithDeveloperTools()
#endif
            .LogToTrace();
}

