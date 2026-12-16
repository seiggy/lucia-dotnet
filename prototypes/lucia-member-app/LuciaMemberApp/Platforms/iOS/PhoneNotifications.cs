using Foundation;
using UserNotifications;

namespace LuciaMemberApp.Platforms.iOS;

/// <summary>
/// Lucia's timers and alerts are local notifications, so they fire with the app closed. Timers are
/// Time Sensitive, so they break through Focus. Each one's id starts with "lucia-" and its kind.
/// </summary>
public static class PhoneNotifications
{
    public const string Prefix = "lucia-";
    private static NotificationPresenter? s_presenter;

    private static UNUserNotificationCenter Center => UNUserNotificationCenter.Current;

    public static async Task EnsureAuthorizedAsync()
    {
        Center.Delegate = s_presenter ??= new NotificationPresenter();
        var (granted, _) = await Center.RequestAuthorizationAsync(
            UNAuthorizationOptions.Alert | UNAuthorizationOptions.Sound | UNAuthorizationOptions.Badge | UNAuthorizationOptions.TimeSensitive);
        if (!granted)
        {
            throw new InvalidOperationException("Notifications are off for Lucia. Turn them on in Settings › Notifications › Lucia.");
        }
    }

    /// <summary>Schedules a notification; a null trigger shows it now. Returns its id.</summary>
    public static async Task<string> ScheduleAsync(string kind, string title, string body, UNNotificationTrigger? trigger, bool timeSensitive)
    {
        await EnsureAuthorizedAsync();
        var id = $"{Prefix}{kind}-{Guid.NewGuid().ToString("N")[..8]}";
        var content = new UNMutableNotificationContent
        {
            Title = title,
            Body = body,
            Sound = UNNotificationSound.Default,
            ThreadIdentifier = $"{Prefix}{kind}",
            InterruptionLevel = timeSensitive ? UNNotificationInterruptionLevel.TimeSensitive : UNNotificationInterruptionLevel.Active,
        };
        await Center.AddNotificationRequestAsync(UNNotificationRequest.FromIdentifier(id, content, trigger ?? UNTimeIntervalNotificationTrigger.CreateTrigger(1, false)));
        return id;
    }

    public static async Task<string> ListAsync()
    {
        var pending = (await Center.GetPendingNotificationRequestsAsync())
            .Where(request => request.Identifier.StartsWith(Prefix, StringComparison.Ordinal))
            .ToList();
        if (pending.Count == 0)
        {
            return "No timers or alerts are scheduled on this iPhone.";
        }
        return string.Join('\n', pending.Select(request =>
        {
            var when = request.Trigger switch
            {
                UNTimeIntervalNotificationTrigger interval when interval.NextTriggerDate is { } next => $"at {Local(next):t}",
                UNCalendarNotificationTrigger calendar when calendar.NextTriggerDate is { } next => $"at {Local(next):g}",
                UNLocationNotificationTrigger place => place.Region.NotifyOnEntry ? "on arrival" : "on leaving",
                _ => "pending",
            };
            return $"{request.Identifier}: {request.Content.Title}, {request.Content.Body} ({when})";
        }));
    }

    public static bool Cancel(string id)
    {
        if (!id.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return false;
        }
        Center.RemovePendingNotificationRequests([id]);
        return true;
    }

    private static DateTime Local(NSDate date) => ((DateTime)date).ToLocalTime();
}
