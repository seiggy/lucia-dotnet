namespace lucia.Tests.Automations;

/// <summary>
/// Time zones for schedule tests. Lucia runs with ICU, where IANA names resolve everywhere; the
/// pre-push hook runs tests in globalization-invariant mode, where Windows can't map IANA names,
/// so the tests use whichever ID this machine resolves. The schedule math is the same either way.
/// </summary>
internal static class TestTimeZones
{
    public static string NewYork { get; } = Resolve("America/New_York", "Eastern Standard Time");

    public static string Chicago { get; } = Resolve("America/Chicago", "Central Standard Time");

    private static string Resolve(string iana, string windows) =>
        TimeZoneInfo.TryFindSystemTimeZoneById(iana, out _) ? iana : windows;
}
