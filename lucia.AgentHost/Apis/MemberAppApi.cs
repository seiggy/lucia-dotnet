using System.Text.Json;
using System.Text.RegularExpressions;

namespace lucia.AgentHost.Apis;

/// <summary>
/// Hosts the desktop companion app: the installer the portal links to, and the Velopack update
/// feed installed apps check. Files come from MemberApp:ReleasesPath (by default the member-app
/// folder shipped with this server). Anonymous, because a first install and Velopack's updater
/// have no member sign-in; nothing here is private.
/// </summary>
public static partial class MemberAppApi
{
    public const string FeedPath = "/member-app/releases";
    public const string InstallerPath = "/member-app/download";
    private const string FeedFile = "releases.win.json";

    public static WebApplication MapMemberAppApi(this WebApplication app)
    {
        var folder = app.Configuration["MemberApp:ReleasesPath"]
            ?? Path.Combine(app.Environment.ContentRootPath, "member-app");

        app.MapGet("/api/member-app", () =>
        {
            var version = LatestVersion(folder);
            return Results.Ok(new
            {
                available = version is not null && Installer(folder) is not null,
                version,
                installerUrl = InstallerPath,
                feedUrl = FeedPath,
            });
        }).AllowAnonymous().WithTags("Member App");

        app.MapGet(InstallerPath, () => Installer(folder) is { } setup
            ? Results.File(setup, "application/vnd.microsoft.portable-executable", "Lucia-Setup.exe")
            : Results.NotFound())
            .AllowAnonymous().WithTags("Member App");

        app.MapGet($"{FeedPath}/{{file}}", (string file) =>
        {
            // Plain file names only: no paths, so nothing outside the releases folder is reachable.
            if (!SafeName().IsMatch(file) || Path.Combine(folder, file) is not { } path || !File.Exists(path))
            {
                return Results.NotFound();
            }
            var type = Path.GetExtension(file).ToLowerInvariant() switch
            {
                ".json" => "application/json",
                ".exe" => "application/vnd.microsoft.portable-executable",
                _ => "application/octet-stream",
            };
            return Results.File(path, type, enableRangeProcessing: true);
        }).AllowAnonymous().WithTags("Member App");

        return app;
    }

    private static string? Installer(string folder) =>
        Directory.Exists(folder) ? Directory.EnumerateFiles(folder, "*-Setup.exe").FirstOrDefault() : null;

    private static string? LatestVersion(string folder)
    {
        var feed = Path.Combine(folder, FeedFile);
        if (!File.Exists(feed))
        {
            return null;
        }
        try
        {
            using var json = JsonDocument.Parse(File.ReadAllText(feed));
            return json.RootElement.GetProperty("Assets").EnumerateArray()
                .Where(a => a.GetProperty("Type").GetString() == "Full")
                .Select(a => a.GetProperty("Version").GetString())
                .Where(v => v is not null)
                .MaxBy(v => Version.TryParse(v!.Split('-', '+')[0], out var parsed) ? parsed : new Version(0, 0));
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return null;
        }
    }

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._-]{0,200}$")]
    private static partial Regex SafeName();
}
