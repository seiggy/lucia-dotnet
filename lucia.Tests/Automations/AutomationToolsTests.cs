using lucia.AgentHost.Automations;
using lucia.Agents.Abstractions;
using lucia.Agents.Family;
using lucia.Data.Sqlite;
using lucia.Tests.Data.Providers;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace lucia.Tests.Automations;

/// <summary>The assistant sets up automations the member asks for, in the member's time zone, but an automation can't make more.</summary>
public sealed class AutomationToolsTests : IAsyncLifetime
{
    private readonly FakeTimeProvider _time = new(DateTimeOffset.Parse("2026-12-09T12:00:00Z"));
    private readonly FamilyMember _alex = new() { Id = "alex", DisplayName = "Alex", Role = FamilyRole.Adult };
    private SqliteStoreEnvironment _environment = null!;
    private AutomationService _automations = null!;
    private ActionBroker _broker = null!;

    public async Task InitializeAsync()
    {
        _environment = await SqliteStoreEnvironment.CreateAsync();
        _automations = new AutomationService(new SqliteMemberDocumentStore(_environment.Config), _time);
        _broker = new ActionBroker(new SqliteActionRecordStore(_environment.Config), new SqliteFamilyMemberStore(_environment.Config), _time, NullLogger<ActionBroker>.Instance);
    }

    public Task DisposeAsync()
    {
        _environment.Dispose();
        return Task.CompletedTask;
    }

    [Fact]
    public async Task TheAssistant_CreatesListsAndDeletesTheMembersAutomations_InTheirTimeZone()
    {
        using var scope = MemberActionScope.Begin(_alex, _broker, timeZone: TestTimeZones.Chicago);
        var tools = AutomationTools.ForCurrentMember(_automations, null, null)!;

        var created = await tools.CreateAsync("Lock-up", "Check the locks and tell me what's open.", "0 22 * * *", allowed: ["light-agent"]);

        var automation = Assert.Single(await _automations.ListAsync("alex"));
        Assert.Contains(automation.Id, created);
        Assert.Equal(TestTimeZones.Chicago, automation.TimeZone);
        Assert.Equal(["light-agent"], automation.Allowed);
        Assert.Contains("Lock-up", await tools.ListAsync());
        Assert.Contains("cron", await tools.CreateAsync("Bad", "x", "every night"));
        await tools.DeleteAsync(automation.Id);
        Assert.Empty(await _automations.ListAsync("alex"));
    }

    [Fact]
    public void AnAutomationRun_CannotCreateAutomations()
    {
        using var scope = MemberActionScope.Begin(_alex, _broker);
        using var run = AutomationPolicyScope.Begin("Nightly", [], []);

        Assert.Null(AutomationTools.ForCurrentMember(_automations, null, null));
    }
}
