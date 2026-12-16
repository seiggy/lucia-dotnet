using CoreLocation;
using Foundation;

namespace LuciaMemberApp.Platforms.iOS;

/// <summary>
/// One-shot location for the assistant, with the place it's at. Asks for When In Use access the
/// first time; the manager stays alive between requests because iOS drops a collected one's callbacks.
/// </summary>
public static class PhoneLocation
{
    private static readonly TimeSpan FixTimeout = TimeSpan.FromSeconds(30);
    private static CLLocationManager? s_manager;

    public static CLLocationManager Manager => s_manager ??= new CLLocationManager { DesiredAccuracy = 10 };

    public static async Task<CLLocation> CurrentAsync()
    {
        await EnsureAuthorizedAsync();
        var fix = new TaskCompletionSource<CLLocation>(TaskCreationOptions.RunContinuationsAsynchronously);
        EventHandler<CLLocationsUpdatedEventArgs> updated = (_, e) =>
        {
            if (e.Locations.LastOrDefault() is { } location)
            {
                fix.TrySetResult(location);
            }
        };
        EventHandler<NSErrorEventArgs> failed = (_, e) => fix.TrySetException(new InvalidOperationException(e.Error.LocalizedDescription));
        Manager.LocationsUpdated += updated;
        Manager.Failed += failed;
        try
        {
            Manager.RequestLocation();
            return await fix.Task.WaitAsync(FixTimeout);
        }
        finally
        {
            Manager.LocationsUpdated -= updated;
            Manager.Failed -= failed;
        }
    }

    /// <summary>A street-level description, such as "123 Main St, Columbus, Ohio, United States"; null when unknown.</summary>
    public static async Task<string?> DescribeAsync(CLLocation location)
    {
        try
        {
            var place = (await new CLGeocoder().ReverseGeocodeLocationAsync(location)).FirstOrDefault();
            if (place is null)
            {
                return null;
            }
            var parts = new[] { place.Name, place.Locality, place.AdministrativeArea, place.Country }
                .Where(part => !string.IsNullOrWhiteSpace(part)).Distinct();
            return string.Join(", ", parts);
        }
        catch (NSErrorException)
        {
            // Offline or rate limited: the coordinates still answer the question.
            return null;
        }
    }

    public static async Task EnsureAuthorizedAsync()
    {
        var manager = Manager;
        if (manager.AuthorizationStatus == CLAuthorizationStatus.NotDetermined)
        {
            var decided = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            EventHandler changed = (_, _) =>
            {
                if (manager.AuthorizationStatus != CLAuthorizationStatus.NotDetermined)
                {
                    decided.TrySetResult();
                }
            };
            manager.DidChangeAuthorization += changed;
            try
            {
                manager.RequestWhenInUseAuthorization();
                await decided.Task.WaitAsync(TimeSpan.FromMinutes(2));
            }
            finally
            {
                manager.DidChangeAuthorization -= changed;
            }
        }
        if (manager.AuthorizationStatus is not (CLAuthorizationStatus.AuthorizedWhenInUse or CLAuthorizationStatus.AuthorizedAlways))
        {
            throw new InvalidOperationException("Location is off for Lucia. Turn it on in Settings › Privacy & Security › Location Services › Lucia.");
        }
    }
}
