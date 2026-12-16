using UIKit;

namespace LuciaMemberApp.Platforms.iOS;

/// <summary>The iPhone app's entry point; Avalonia starts from <see cref="AppDelegate"/>.</summary>
public static class IosProgram
{
    private static void Main(string[] args) => UIApplication.Main(args, null, typeof(AppDelegate));
}
