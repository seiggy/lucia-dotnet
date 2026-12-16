using Avalonia.iOS;
using Foundation;

namespace LuciaMemberApp.Platforms.iOS;

/// <summary>Starts Lucia on iPhone. lucia:// pairing links reach the app through Avalonia's activation events.</summary>
[Register("AppDelegate")]
#pragma warning disable CA1711 // UIKit's naming
public partial class AppDelegate : AvaloniaAppDelegate<App>
#pragma warning restore CA1711
{
}
