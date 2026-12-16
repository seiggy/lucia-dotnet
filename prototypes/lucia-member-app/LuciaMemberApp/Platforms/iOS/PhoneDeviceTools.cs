using System.Globalization;
using System.Text.Json;
using CoreLocation;
using Foundation;
using LuciaMemberApp.Services.DeviceTools;
using UserNotifications;

namespace LuciaMemberApp.Platforms.iOS;

/// <summary>
/// What an iPhone offers Lucia: its location, timers and alerts (local notifications that fire with
/// the app closed), Reminders, and its battery and motion. Location, activity, and Reminders ask
/// the member first; timers and alerts only schedule a notification on this phone, so they don't.
/// </summary>
public static class PhoneDeviceTools
{
    private const string NoArguments = """{"type":"object","properties":{}}""";

    public static IReadOnlyList<DeviceTool> Create() =>
    [
        new("PhoneGetLocation",
            "Gets the member's iPhone location now: coordinates, accuracy, and the street address or place. Use for where am I, nearby, or setting an arrival alert for the current spot.",
            NoArguments, ChangesState: false,
            _ => "Share this iPhone's current location",
            async _ =>
            {
                var location = await PhoneLocation.CurrentAsync();
                var place = await PhoneLocation.DescribeAsync(location);
                var c = location.Coordinate;
                return string.Join('\n',
                    $"Latitude {c.Latitude.ToString("0.00000", CultureInfo.InvariantCulture)}, longitude {c.Longitude.ToString("0.00000", CultureInfo.InvariantCulture)} (±{location.HorizontalAccuracy:0} m)",
                    place is null ? "Place: unknown" : $"Place: {place}",
                    location.Speed > 0.5 ? $"Moving at {location.Speed * 3.6:0} km/h" : "Not moving",
                    $"Measured {((DateTime)location.Timestamp).ToLocalTime():t}");
            },
            AsksFor: _ => true),

        new("PhoneSetTimer",
            "Starts a timer on the member's iPhone. It alerts even if Lucia is closed or Focus is on. Give minutes and/or seconds, and a short label.",
            """{"type":"object","properties":{"minutes":{"type":"number","description":"Minutes; may be fractional."},"seconds":{"type":"number"},"label":{"type":"string","description":"What the timer is for, such as Pasta."}}}""",
            ChangesState: true,
            args => $"Set a {Duration(TimerSeconds(args))} timer{Label(args)}",
            async args =>
            {
                var seconds = TimerSeconds(args);
                var label = Text(args, "label") ?? "Timer";
                var id = await PhoneNotifications.ScheduleAsync("timer", label, $"Your {Duration(seconds)} timer is done.",
                    UNTimeIntervalNotificationTrigger.CreateTrigger(seconds, false), timeSensitive: true);
                return $"Timer {id} set for {Duration(seconds)}; it goes off at {DateTime.Now.AddSeconds(seconds):t}.";
            },
            AsksFor: _ => false),

        new("PhoneScheduleAlert",
            "Alerts the member on their iPhone at a date and time, with a message. Use for reminders like call Mom at 6.",
            """{"type":"object","properties":{"message":{"type":"string"},"at":{"type":"string","description":"Local date and time, ISO 8601, such as 2026-12-09T07:30."}},"required":["message","at"]}""",
            ChangesState: true,
            args => $"Alert at {When(args):g}: {Text(args, "message")}",
            async args =>
            {
                var at = When(args);
                if (at <= DateTimeOffset.Now)
                {
                    throw new InvalidOperationException("That time has already passed.");
                }
                var parts = NSCalendar.CurrentCalendar.Components(
                    NSCalendarUnit.Year | NSCalendarUnit.Month | NSCalendarUnit.Day | NSCalendarUnit.Hour | NSCalendarUnit.Minute, (NSDate)at.UtcDateTime);
                var id = await PhoneNotifications.ScheduleAsync("alert", "Lucia", Text(args, "message") ?? "Reminder",
                    UNCalendarNotificationTrigger.CreateTrigger(parts, false), timeSensitive: true);
                return $"Alert {id} set for {at:g}.";
            },
            AsksFor: _ => false),

        new("PhoneAlertAtPlace",
            "Alerts the member on their iPhone when they arrive at or leave a place, by coordinates. Get coordinates from PhoneGetLocation or Home Assistant zones.",
            """{"type":"object","properties":{"message":{"type":"string"},"latitude":{"type":"number"},"longitude":{"type":"number"},"radiusMeters":{"type":"number","description":"100 to 2000; default 150."},"when":{"type":"string","enum":["arrive","leave"]}},"required":["message","latitude","longitude","when"]}""",
            ChangesState: true,
            args => $"Alert when you {(Text(args, "when") == "leave" ? "leave" : "arrive at")} {Number(args, "latitude"):0.0000}, {Number(args, "longitude"):0.0000}: {Text(args, "message")}",
            async args =>
            {
                await PhoneLocation.EnsureAuthorizedAsync();
                var leaving = Text(args, "when") == "leave";
                var radius = Math.Clamp(Number(args, "radiusMeters") ?? 150, 100, 2000);
                var center = new CLLocationCoordinate2D(Number(args, "latitude") ?? throw new ArgumentException("latitude is required"),
                    Number(args, "longitude") ?? throw new ArgumentException("longitude is required"));
                var region = new CLCircularRegion(center, radius, $"lucia-place-{Guid.NewGuid():N}") { NotifyOnEntry = !leaving, NotifyOnExit = leaving };
                var id = await PhoneNotifications.ScheduleAsync("place", "Lucia", Text(args, "message") ?? "You're here.",
                    UNLocationNotificationTrigger.CreateTrigger(region, false), timeSensitive: true);
                return $"Alert {id} set for when you {(leaving ? "leave" : "arrive")} within {radius:0} m.";
            },
            AsksFor: _ => false),

        new("PhoneNotify",
            "Shows a notification on the member's iPhone now, such as a heads-up from another device's task.",
            """{"type":"object","properties":{"title":{"type":"string"},"message":{"type":"string"}},"required":["message"]}""",
            ChangesState: true,
            args => $"Notify: {Text(args, "message")}",
            async args =>
            {
                var id = await PhoneNotifications.ScheduleAsync("note", Text(args, "title") ?? "Lucia", Text(args, "message") ?? string.Empty, null, timeSensitive: false);
                return $"Shown ({id}).";
            },
            AsksFor: _ => false),

        new("PhoneListAlerts",
            "Lists the timers and alerts Lucia has scheduled on the member's iPhone, with their ids.",
            NoArguments, ChangesState: false,
            _ => "List this iPhone's timers and alerts",
            _ => PhoneNotifications.ListAsync()),

        new("PhoneCancelAlert",
            "Cancels a timer or alert Lucia scheduled on the member's iPhone, by the id PhoneListAlerts or PhoneSetTimer returned.",
            """{"type":"object","properties":{"id":{"type":"string"}},"required":["id"]}""",
            ChangesState: true,
            args => $"Cancel {Text(args, "id")}",
            args => Task.FromResult(PhoneNotifications.Cancel(Text(args, "id") ?? string.Empty)
                ? "Cancelled." : "That isn't one of Lucia's timers or alerts."),
            AsksFor: _ => false),

        new("PhoneAddReminder",
            "Adds a reminder to the member's Reminders app, optionally due at a local date and time (ISO 8601).",
            """{"type":"object","properties":{"title":{"type":"string"},"notes":{"type":"string"},"due":{"type":"string","description":"Local date and time, ISO 8601."}},"required":["title"]}""",
            ChangesState: true,
            args => $"Add to Reminders: {Text(args, "title")}" + (Text(args, "due") is null ? string.Empty : $", due {When(args, "due"):g}"),
            args => PhoneReminders.AddAsync(Text(args, "title") ?? "Reminder", Text(args, "notes"), Text(args, "due") is null ? null : When(args, "due"))),

        new("PhoneGetStatus",
            "Reads the member's iPhone battery level and charging, Low Power Mode, thermal state, model, iOS version, and local time zone.",
            NoArguments, ChangesState: false,
            _ => "Read this iPhone's battery and status",
            _ => Task.FromResult(PhoneStatus.Describe())),

        new("PhoneGetActivity",
            "Reads the member's steps, distance, and floors today from their iPhone, and whether they're walking, driving, or still right now.",
            NoArguments, ChangesState: false,
            _ => "Share today's steps and activity",
            _ => PhoneStatus.ActivityTodayAsync(),
            AsksFor: _ => true),
    ];

    private static string? Text(JsonElement args, string name) =>
        args.ValueKind == JsonValueKind.Object && args.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            && value.GetString() is { Length: > 0 } text ? text : null;

    private static double? Number(JsonElement args, string name) =>
        args.ValueKind == JsonValueKind.Object && args.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number
            ? value.GetDouble() : null;

    private static double TimerSeconds(JsonElement args)
    {
        var seconds = (Number(args, "minutes") ?? 0) * 60 + (Number(args, "seconds") ?? 0);
        return seconds is >= 1 and <= 86_400 ? seconds : throw new ArgumentException("A timer runs from 1 second to 24 hours.");
    }

    private static DateTimeOffset When(JsonElement args, string name = "at") =>
        DateTimeOffset.TryParse(Text(args, name), CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var at)
            ? at : throw new ArgumentException($"{name} must be a date and time like 2026-12-09T07:30.");

    private static string Label(JsonElement args) => Text(args, "label") is { } label ? $" ({label})" : string.Empty;

    private static string Duration(double seconds)
    {
        var span = TimeSpan.FromSeconds(seconds);
        return span.TotalHours >= 1 ? $"{(int)span.TotalHours} h {span.Minutes} min"
            : span.TotalMinutes >= 1 ? (span.Seconds == 0 ? $"{(int)span.TotalMinutes}-minute" : $"{(int)span.TotalMinutes} min {span.Seconds} s")
            : $"{span.Seconds}-second";
    }
}
