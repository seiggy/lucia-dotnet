using EventKit;
using Foundation;

namespace LuciaMemberApp.Platforms.iOS;

/// <summary>Adds reminders to the member's default Reminders list, after the member approves.</summary>
public static class PhoneReminders
{
    private static EKEventStore? s_store;

    public static async Task<string> AddAsync(string title, string? notes, DateTimeOffset? due)
    {
        var store = s_store ??= new EKEventStore();
        var (granted, _) = await store.RequestFullAccessToRemindersAsync();
        if (!granted)
        {
            throw new InvalidOperationException("Lucia can't use Reminders. Allow it in Settings › Privacy & Security › Reminders › Lucia.");
        }

        var reminder = EKReminder.Create(store);
        reminder.Title = title;
        reminder.Notes = notes;
        reminder.Calendar = store.DefaultCalendarForNewReminders;
        if (due is { } when)
        {
            var date = (NSDate)when.UtcDateTime;
            reminder.DueDateComponents = NSCalendar.CurrentCalendar.Components(
                NSCalendarUnit.Year | NSCalendarUnit.Month | NSCalendarUnit.Day | NSCalendarUnit.Hour | NSCalendarUnit.Minute, date);
            reminder.AddAlarm(EKAlarm.FromDate(date));
        }
        if (!store.SaveReminder(reminder, true, out var error))
        {
            throw new InvalidOperationException(error?.LocalizedDescription ?? "Reminders didn't save it.");
        }
        return due is { } at
            ? $"Added \"{title}\" to {reminder.Calendar?.Title ?? "Reminders"}, due {at.ToLocalTime():g}."
            : $"Added \"{title}\" to {reminder.Calendar?.Title ?? "Reminders"}.";
    }
}
