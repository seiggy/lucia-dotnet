using UserNotifications;

namespace LuciaMemberApp.Platforms.iOS;

/// <summary>Shows Lucia's timers and alerts as banners even while the app is open.</summary>
public sealed class NotificationPresenter : UNUserNotificationCenterDelegate
{
    public override void WillPresentNotification(UNUserNotificationCenter center, UNNotification notification, Action<UNNotificationPresentationOptions> completionHandler) =>
        completionHandler(UNNotificationPresentationOptions.Banner | UNNotificationPresentationOptions.List | UNNotificationPresentationOptions.Sound);
}
