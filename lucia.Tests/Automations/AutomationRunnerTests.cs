using lucia.AgentHost.Automations;
using lucia.AgentHost.Conversation;
using lucia.AgentHost.Conversation.Models;
using lucia.AgentHost.DeviceTools;
using lucia.Agents.Harness;
using System.Text.Json;
using lucia.Agents.Abstractions;
using lucia.Agents.Family;
using lucia.Agents.Services;
using lucia.Data.InMemory;
using lucia.Data.Sqlite;
using lucia.Tests.Data.Providers;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace lucia.Tests.Automations;

/// <summary>
/// Scheduled runs go through the conversation pipeline as their owner, under the automation's
/// permissions, and surface as an unread chat only when something needs the member's attention.
/// </summary>
public sealed class AutomationRunnerTests : IAsyncLifetime
{
    private readonly FakeTimeProvider _time = new(DateTimeOffset.Parse("2026-12-09T12:00:00Z"));
    private readonly InMemoryMemoryStore _memories = new();
    private SqliteStoreEnvironment _environment = null!;
    private AutomationService _automations = null!;
    private SqliteFamilyMemberStore _members = null!;
    private Func<ConversationRequest, AutomationPolicyScope?, string> _reply = (_, _) => "";
    private ConversationRequest? _sent;

    public async Task InitializeAsync()
    {
        _environment = await SqliteStoreEnvironment.CreateAsync();
        _automations = new AutomationService(new SqliteMemberDocumentStore(_environment.Config), _time);
        _members = new SqliteFamilyMemberStore(_environment.Config);
        _links = new DeviceLinkRegistry(_time);
        await _members.UpsertAsync(new FamilyMember { Id = "alex", DisplayName = "Alex", Role = FamilyRole.Adult });
    }

    public Task DisposeAsync()
    {
        _environment.Dispose();
        return Task.CompletedTask;
    }

    private AutomationRunner Runner() => new(
        (request, _) =>
        {
            _sent = request;
            var text = _reply(request, AutomationPolicyScope.Current);
            return Task.FromResult(ProcessingResult.LlmCompleted(new ConversationResponse { Type = "llm", Text = text, ConversationId = request.Context.ConversationId }));
        },
        _automations, _members, new ChatHistoryProvider(_memories), _time, NullLogger<AutomationRunner>.Instance, _runs, _links);

    private readonly DeviceRunRegistry _runs = new();

    private DeviceLinkRegistry _links = null!;

    private Task<Automation> CreateAsync(string owner = "alex") => _automations.CreateAsync(owner, new AutomationRequest
    {
        Name = "Morning check",
        Prompt = "Check whether any doors are unlocked.",
        Cron = "0 7 * * *",
        TimeZone = TestTimeZones.Chicago,
        AgentId = "butler",
        Allowed = ["light-agent"],
        Blocked = ["UnlockDoor"],
    });

    [Fact]
    public async Task ARunWithNothingToReport_IsArchivedAndNotUnread()
    {
        var automation = await CreateAsync();
        _reply = (_, _) => "NOTHING_TO_REPORT";

        var run = await Runner().RunAsync(automation);

        Assert.Equal("quiet", run!.Status);
        Assert.False(run.Unread);
        Assert.Contains(run.ConversationId!, await new ChatHistoryProvider(_memories).GetArchivedAsync("member:alex"));
        var saved = await _automations.GetAsync("alex", automation.Id);
        Assert.Equal(run.ConversationId, Assert.Single(saved!.Runs).ConversationId);
        Assert.Equal(DateTimeOffset.Parse("2026-12-09T13:00:00Z"), saved.NextRunAt);
    }

    [Fact]
    public async Task ARunReportingSomething_StaysUnread_AndRunsAsTheOwnerUnderItsPermissions()
    {
        var automation = await CreateAsync();
        AutomationPolicyScope? seen = null;
        _reply = (_, scope) => { seen = scope; return "The back door is unlocked."; };

        var run = await Runner().RunAsync(automation);

        Assert.Equal("reported", run!.Status);
        Assert.True(run.Unread);
        Assert.Equal("The back door is unlocked.", run.Summary);
        Assert.Equal("alex", _sent!.Context.MemberId);
        Assert.True(_sent.Context.IsMemberApp);
        Assert.Equal("butler", _sent.AgentId);
        Assert.Contains("Check whether any doors are unlocked.", _sent.Text);
        Assert.NotNull(seen);
        Assert.NotNull(seen!.Refusal("lock-agent", "UnlockDoor"));
        Assert.Null(AutomationPolicyScope.Current);

        var runs = await _automations.RunsByConversationAsync("alex");
        Assert.True(runs[run.ConversationId!].Unread);
        Assert.True(await _automations.MarkReadAsync("alex", run.ConversationId!));
        Assert.False((await _automations.RunsByConversationAsync("alex"))[run.ConversationId!].Unread);
    }

    [Fact]
    public async Task ARefusedAction_IsReportedEvenWhenTheAgentSaysThereIsNothingToReport()
    {
        var automation = await CreateAsync();
        _reply = (_, scope) => { scope!.Refusal("lock-agent", "UnlockDoorAsync"); return "NOTHING_TO_REPORT"; };

        var run = await Runner().RunAsync(automation);

        Assert.Equal("reported", run!.Status);
        Assert.Equal(["UnlockDoor"], run.Refused);
        Assert.Empty(await new ChatHistoryProvider(_memories).GetArchivedAsync("member:alex"));
    }

    [Fact]
    public async Task AnInactiveOwner_FailsTheRunWithoutRunningAnything()
    {
        var automation = await CreateAsync();
        await _members.UpsertAsync(new FamilyMember { Id = "alex", DisplayName = "Alex", Role = FamilyRole.Adult, IsActive = false });

        var run = await Runner().RunAsync(automation);

        Assert.Equal("failed", run!.Status);
        Assert.Null(_sent);
    }

    private static DeviceToolDeclaration Tool(string name) =>
        new(name, name, JsonDocument.Parse("""{"type":"object"}""").RootElement.Clone());

    private Task<Automation> CreateOnDeviceAsync() => _automations.CreateAsync("alex", new AutomationRequest
    {
        Name = "Prices",
        Prompt = "Check the price of the blue kettle.",
        Cron = "0 9 * * *",
        TimeZone = "UTC",
        DeviceId = "alex-pc",
        DeviceTools = ["OpenWebPage", "ReadPage"],
        Sites = ["https://www.Example.com/kettles", "shop.example.org"],
    });

    [Fact]
    public async Task ARunOnADevice_OffersOnlyItsChosenTools_AndSendsCallsWithItsSites()
    {
        _links.Register("alex", "alex-pc", "Alex's PC", "windows", null, [Tool("OpenWebPage"), Tool("ReadPage"), Tool("RunShellCommand")]);
        var automation = await CreateOnDeviceAsync();
        Assert.Equal(["www.example.com", "shop.example.org"], automation.Sites);
        DeviceRun? run = null;
        _reply = (_, scope) =>
        {
            run = DeviceRunScope.Current;
            Assert.True(run!.Dispatch!("alex-pc", new DeviceToolCall("ReadPage", JsonDocument.Parse("{}").RootElement)));
            Assert.Null(scope!.Refusal(lucia.Agents.Family.RolePresets.DeviceAgentId, "OpenWebPage"));
            return "The kettle is $30.";
        };

        var result = await Runner().RunAsync(automation);

        Assert.Equal("reported", result!.Status);
        Assert.Equal(["OpenWebPage", "ReadPage"], run!.Tools.Select(t => t.Name));
        Assert.True(run.ApprovesConsent);
        var sent = Assert.Single((await _links.WaitAsync("alex", "alex-pc", TimeSpan.Zero, default))!);
        Assert.Equal(["www.example.com", "shop.example.org"], sent.AllowedSites);
        Assert.Equal("ReadPage", sent.Name);
    }

    [Fact]
    public async Task ARunWhoseDeviceGoesOffline_WaitsAndIsRecordedOnceItResumes()
    {
        _links.Register("alex", "alex-pc", "Alex's PC", "windows", null, [Tool("OpenWebPage"), Tool("ReadPage")]);
        var automation = await CreateOnDeviceAsync();
        var runs = new DeviceRunRegistry { HibernateAfter = TimeSpan.FromMilliseconds(50) };
        var runner = new AutomationRunner(
            async (_, ct) =>
            {
                _time.Advance(TimeSpan.FromMinutes(5));
                var result = await DeviceRunScope.Current!.RequestAsync("ReadPage", JsonDocument.Parse("{}").RootElement, ct);
                return ProcessingResult.LlmCompleted(new ConversationResponse { Type = "llm", Text = result.Output });
            },
            _automations, _members, new ChatHistoryProvider(_memories), _time, NullLogger<AutomationRunner>.Instance, runs, _links);

        var waiting = await runner.RunAsync(automation);

        Assert.Equal("waiting", waiting!.Status);
        Assert.False(waiting.Unread);
        var recipe = new DeviceRunRecipe
        {
            MemberId = "alex",
            DeviceId = $"automation:{automation.Id}",
            From = "automation",
            ConversationId = waiting.ConversationId,
            AutomationId = automation.Id,
            Request = new ConversationRequest { Text = "x", Context = new ConversationContext { ConversationId = waiting.ConversationId } },
        };
        await runner.ResumeAsync(automation.Id, recipe, new DeviceRun("alex", recipe.DeviceId, []),
            _ => Task.FromResult(ProcessingResult.LlmCompleted(new ConversationResponse { Type = "llm", Text = "The kettle is $30." })), CancellationToken.None);

        var recorded = Assert.Single((await _automations.GetAsync("alex", automation.Id))!.Runs);
        Assert.Equal("reported", recorded.Status);
        Assert.Equal(waiting.ConversationId, recorded.ConversationId);
        Assert.Equal("The kettle is $30.", recorded.Summary);
    }

    [Fact]
    public async Task ARunOnAnOfflineDevice_FailsWithoutRunning()
    {
        var automation = await CreateOnDeviceAsync();

        var run = await Runner().RunAsync(automation);

        Assert.Equal("failed", run!.Status);
        Assert.Contains("isn't online", run.Summary);
        Assert.Null(_sent);
    }

    [Fact]
    public async Task ARun_StopsAtItsOwnTimeout()
    {
        var automation = await _automations.CreateAsync("alex", new AutomationRequest
        {
            Name = "Slow", Prompt = "Take your time.", Cron = "0 7 * * *", TimeZone = "UTC", TimeoutMinutes = 15,
        });
        Assert.Equal(15, automation.TimeoutMinutes);
        var runner = new AutomationRunner(
            async (_, ct) => { await Task.Delay(Timeout.Infinite, ct); return null!; },
            _automations, _members, new ChatHistoryProvider(_memories), _time, NullLogger<AutomationRunner>.Instance, _runs, _links);

        var running = runner.RunAsync(automation);
        while (!running.IsCompleted && _time.GetUtcNow() < DateTimeOffset.Parse("2026-12-09T13:00:00Z"))
        {
            await Task.Delay(10);
            _time.Advance(TimeSpan.FromMinutes(1));
        }
        var run = await running.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal("failed", run!.Status);
        Assert.Contains("15 minutes", run.Summary);
    }

    [Fact]
    public async Task ATimeout_IsOneOfThePresets_OrNone()
    {
        Assert.Equal(30, (await CreateAsync()).TimeoutMinutes);
        Assert.Null((await _automations.CreateAsync("alex", new AutomationRequest { Name = "x", Prompt = "y", Cron = "0 7 * * *", TimeZone = "UTC", TimeoutMinutes = null })).TimeoutMinutes);
        await Assert.ThrowsAsync<ArgumentException>(() => _automations.CreateAsync("alex", new AutomationRequest { Name = "x", Prompt = "y", Cron = "0 7 * * *", TimeZone = "UTC", TimeoutMinutes = 7 }));
    }

    [Fact]
    public void SavingMemories_RunsOnlyWhenTheAutomationAllowsIt_WhileReadingAlwaysRuns()
    {
        Assert.Contains(AutomationService.ToolCapabilities, t => t.Id == "memory_remember");
        using (var allowed = AutomationPolicyScope.Begin("Notes", ["memory_remember"], []))
        {
            Assert.Null(allowed.Refusal("lucia-assistant", "memory_remember"));
            Assert.NotNull(allowed.Refusal("lucia-assistant", "memory_forget"));
        }
        using var lookOnly = AutomationPolicyScope.Begin("Notes", [], []);
        Assert.NotNull(lookOnly.Refusal("lucia-assistant", "memory_remember"));
        Assert.Null(lookOnly.Refusal("lucia-assistant", "memory_search"));
    }

    [Fact]
    public void TheWeekPreview_CountsEachLocalDaysRuns_FromToday()
    {
        // Saturday 2027-03-13 06:00 in New York, the day before daylight saving starts.
        var days = AutomationService.PreviewDays("0 7 * * 1-5", TestTimeZones.NewYork, DateTimeOffset.Parse("2027-03-13T11:00:00Z"), 7);

        Assert.Equal(7, days.Count);
        Assert.Equal(new DateOnly(2027, 3, 13), days[0].Date);
        Assert.Equal([0, 0, 1, 1, 1, 1, 1], days.Select(d => d.Runs));
        Assert.Equal(new TimeOnly(7, 0), days[2].First);
        Assert.Null(days[0].First);
        Assert.Equal(96, AutomationService.PreviewDays("*/15 * * * *", "UTC", DateTimeOffset.Parse("2027-03-13T00:00:00Z"), 7)[1].Runs);
    }

    [Fact]
    public async Task Schedules_FollowTheMembersTimeZone_AndRejectBadInput()
    {
        var next = AutomationService.NextOccurrences("30 8 * * 1-5", TestTimeZones.NewYork, DateTimeOffset.Parse("2027-03-12T00:00:00Z"), 2);

        // Friday before the US daylight-saving change, then the Monday after it.
        Assert.Equal([DateTimeOffset.Parse("2027-03-12T13:30:00Z"), DateTimeOffset.Parse("2027-03-15T12:30:00Z")], next);
        await Assert.ThrowsAsync<ArgumentException>(() => _automations.CreateAsync("alex", new AutomationRequest { Name = "x", Prompt = "y", Cron = "every day", TimeZone = "UTC" }));
        await Assert.ThrowsAsync<ArgumentException>(() => _automations.CreateAsync("alex", new AutomationRequest { Name = "x", Prompt = "y", Cron = "0 7 * * *", TimeZone = "Mars/Olympus" }));
    }

    [Fact]
    public async Task OnlyEnabledDueAutomations_AreListedAsDue()
    {
        var due = await CreateAsync();
        await _automations.UpdateAsync("alex", due.Id, new AutomationRequest { Name = "Off", Prompt = "p", Cron = "0 7 * * *", TimeZone = "UTC", Enabled = false });
        var on = await CreateAsync();

        Assert.Empty(await _automations.ListDueAsync());
        _time.Advance(TimeSpan.FromDays(1));
        Assert.Equal(on.Id, Assert.Single(await _automations.ListDueAsync()).Id);
    }
}
