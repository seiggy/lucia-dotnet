#if WINDOWS
using Avalonia.Controls;
using Avalonia.Platform;
using Microsoft.Web.WebView2.Core;

namespace LuciaMemberApp.Services.DeviceTools.Web;

/// <summary>
/// Reaches the WebView2 behind Avalonia's web view to add a script that runs at document
/// creation, before page scripts. Avalonia doesn't expose this itself.
/// </summary>
public static class WebView2Scripts
{
    public static async Task AddOnDocumentCreatedAsync(NativeWebView view, string script)
    {
        if (view.TryGetPlatformHandle() is IWindowsWebView2PlatformHandle { CoreWebView2: not 0 } handle)
        {
            var core = CoreWebView2.CreateFromComICoreWebView2(handle.CoreWebView2);
            await core.AddScriptToExecuteOnDocumentCreatedAsync(script);
        }
    }
}
#endif
