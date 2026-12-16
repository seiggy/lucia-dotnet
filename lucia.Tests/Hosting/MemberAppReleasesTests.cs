using System.Net.Http.Json;
using System.Net;
using System.Text.Json;
using lucia.AgentHost.Apis;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;

namespace lucia.Tests.Hosting;

public sealed class MemberAppReleasesTests : IDisposable
{
    private readonly DirectoryInfo _releases = Directory.CreateTempSubdirectory("lucia-app-releases-");

    public void Dispose() => _releases.Delete(recursive: true);

    private async Task<WebApplication> StartAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Configuration["MemberApp:ReleasesPath"] = _releases.FullName;
        var app = builder.Build();
        app.MapMemberAppApi();
        await app.StartAsync();
        return app;
    }

    [Fact]
    public async Task ThePortalOffersTheInstaller_AndTheAppFindsItsUpdateFeed()
    {
        File.WriteAllText(Path.Combine(_releases.FullName, "releases.win.json"), """
            {"Assets":[
              {"PackageId":"LuciaMemberApp","Version":"0.9.0","Type":"Full","FileName":"LuciaMemberApp-0.9.0-full.nupkg"},
              {"PackageId":"LuciaMemberApp","Version":"0.10.0","Type":"Full","FileName":"LuciaMemberApp-0.10.0-full.nupkg"},
              {"PackageId":"LuciaMemberApp","Version":"0.10.0","Type":"Delta","FileName":"LuciaMemberApp-0.10.0-delta.nupkg"}
            ]}
            """);
        File.WriteAllBytes(Path.Combine(_releases.FullName, "LuciaMemberApp-win-Setup.exe"), [1, 2, 3]);
        await using var app = await StartAsync();
        var client = app.GetTestClient();

        var info = await client.GetFromJsonAsync<JsonElement>("/api/member-app");
        Assert.True(info.GetProperty("available").GetBoolean());
        Assert.Equal("0.10.0", info.GetProperty("version").GetString());
        Assert.Equal("/member-app/download", info.GetProperty("installerUrl").GetString());

        var installer = await client.GetAsync("/member-app/download");
        Assert.Equal([1, 2, 3], await installer.Content.ReadAsByteArrayAsync());
        Assert.Equal("Lucia-Setup.exe", installer.Content.Headers.ContentDisposition?.FileNameStar ?? installer.Content.Headers.ContentDisposition?.FileName);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/member-app/releases/releases.win.json")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/member-app/releases/..%2Fsecrets.json")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/member-app/releases/missing.nupkg")).StatusCode);
    }

    [Fact]
    public async Task WithNoReleases_ThePortalSaysTheAppIsntAvailable()
    {
        await using var app = await StartAsync();

        var info = await app.GetTestClient().GetFromJsonAsync<JsonElement>("/api/member-app");

        Assert.False(info.GetProperty("available").GetBoolean());
        Assert.Equal(HttpStatusCode.NotFound, (await app.GetTestClient().GetAsync("/member-app/download")).StatusCode);
    }
}
