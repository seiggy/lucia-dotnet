using System.Text.Json;
using Cronos;
using lucia.Agents.Abstractions;

namespace lucia.AgentHost.Automations;

/// <summary>
/// Members' automations, kept in the member document store. Automations are personal: they run
/// as their owner, and only the owner sees or changes them.
/// </summary>
public sealed class AutomationService(IMemberDocumentStore store, TimeProvider time)
{
    public const string Collection = "automations";
    public const int MaxPrompt = 4_000;
    private const int KeptRuns = 20;

    /// <summary>The run time limits a member can pick, in minutes; null means no limit.</summary>
    public static readonly IReadOnlyList<int> TimeoutPresets = [15, 30, 60, 120, 240];

    public const int DefaultTimeoutMinutes = 30;

    /// <summary>
    /// Tools an automation can be allowed or blocked by name, beside the agents. Reading memories is
    /// read-only and always runs; saving and forgetting change things, so they need allowing.
    /// </summary>
    public static IReadOnlyList<(string Id, string Name, string Description)> ToolCapabilities { get; } =
    [
        ("memory_remember", "Save memories", "Saves a fact or preference to your personal memory when the prompt asks it to."),
        ("memory_forget", "Forget memories", "Removes a saved fact or preference from your personal memory when the prompt asks it to."),
    ];

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<IReadOnlyList<Automation>> ListAsync(string memberId, CancellationToken ct = default) =>
        [.. (await store.ListAsync(Collection, memberId, includeShared: false, ct).ConfigureAwait(false))
            .Select(Read).OfType<Automation>().OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)];

    public async Task<Automation?> GetAsync(string memberId, string id, CancellationToken ct = default) =>
        await store.GetAsync(Collection, id, ct).ConfigureAwait(false) is { } doc && doc.OwnerId == memberId ? Read(doc) : null;

    /// <summary>Every member's enabled automations that are due.</summary>
    public async Task<IReadOnlyList<Automation>> ListDueAsync(CancellationToken ct = default)
    {
        var now = time.GetUtcNow();
        return [.. (await store.ListAsync(Collection, null, includeShared: false, ct).ConfigureAwait(false))
            .Select(Read).OfType<Automation>().Where(a => a.Enabled && a.NextRunAt <= now)];
    }

    public async Task<Automation> CreateAsync(string memberId, AutomationRequest request, CancellationToken ct = default)
    {
        var automation = Build(Guid.NewGuid().ToString("N"), memberId, request, []);
        await SaveAsync(automation, ct).ConfigureAwait(false);
        return automation;
    }

    /// <summary>Changes the member's own automation; null when it isn't theirs.</summary>
    public async Task<Automation?> UpdateAsync(string memberId, string id, AutomationRequest request, CancellationToken ct = default)
    {
        if (await GetAsync(memberId, id, ct).ConfigureAwait(false) is not { } existing)
        {
            return null;
        }
        var automation = Build(id, memberId, request, existing.Runs);
        await SaveAsync(automation, ct).ConfigureAwait(false);
        return automation;
    }

    public Task<bool> DeleteAsync(string memberId, string id, CancellationToken ct = default) =>
        store.DeleteAsync(Collection, memberId, id, ct);

    /// <summary>Records a run and moves the schedule on from now.</summary>
    public async Task<Automation?> RecordRunAsync(Automation automation, AutomationRun run, CancellationToken ct = default)
    {
        // Re-read so an edit made while the run was going isn't lost.
        if (await GetAsync(automation.OwnerId, automation.Id, ct).ConfigureAwait(false) is not { } current)
        {
            return null;
        }
        // A resumed run replaces its "waiting" entry, keeping anything it was refused before it paused.
        var earlier = run.ConversationId is null ? null : current.Runs.FirstOrDefault(r => r.ConversationId == run.ConversationId);
        if (earlier is not null && earlier.Refused.Count > 0)
        {
            run = run with { Refused = [.. earlier.Refused.Concat(run.Refused).Distinct(StringComparer.Ordinal)] };
        }
        var updated = current with
        {
            Runs = [run, .. current.Runs.Where(r => r != earlier).Take(KeptRuns - 1)],
            NextRunAt = NextOccurrences(current.Cron, current.TimeZone, time.GetUtcNow(), 1).FirstOrDefault(),
        };
        await SaveAsync(updated, ct).ConfigureAwait(false);
        return updated;
    }

    /// <summary>Marks the member's automation chat as seen. False when no unread run has that chat.</summary>
    public async Task<bool> MarkReadAsync(string memberId, string conversationId, CancellationToken ct = default)
    {
        foreach (var automation in await ListAsync(memberId, ct).ConfigureAwait(false))
        {
            if (automation.Runs.Any(r => r.ConversationId == conversationId && r.Unread))
            {
                await SaveAsync(automation with
                {
                    Runs = [.. automation.Runs.Select(r => r.ConversationId == conversationId ? r with { Unread = false } : r)],
                }, ct).ConfigureAwait(false);
                return true;
            }
        }
        return false;
    }

    /// <summary>The member's automation chats: which automation each came from and whether it's unread.</summary>
    public async Task<IReadOnlyDictionary<string, (string AutomationId, bool Unread)>> RunsByConversationAsync(string memberId, CancellationToken ct = default)
    {
        var runs = new Dictionary<string, (string, bool)>(StringComparer.Ordinal);
        foreach (var automation in await ListAsync(memberId, ct).ConfigureAwait(false))
        {
            foreach (var run in automation.Runs.Where(r => r.ConversationId is not null))
            {
                runs[run.ConversationId!] = (automation.Id, run.Unread);
            }
        }
        return runs;
    }

    /// <summary>The next <paramref name="count"/> times a schedule fires after <paramref name="from"/>; throws on a bad schedule.</summary>
    public static IReadOnlyList<DateTimeOffset> NextOccurrences(string cron, string timeZone, DateTimeOffset from, int count)
    {
        var expression = ParseCron(cron);
        var zone = ParseZone(timeZone);
        var next = new List<DateTimeOffset>(count);
        var cursor = from;
        while (next.Count < count && expression.GetNextOccurrence(cursor, zone) is { } occurrence)
        {
            next.Add(occurrence);
            cursor = occurrence;
        }
        return next;
    }

    /// <summary>
    /// The <paramref name="days"/> local days starting today, in the schedule's time zone, with how
    /// many runs fall on each. Days without runs are included, so a week strip has every day.
    /// </summary>
    public static IReadOnlyList<ScheduleDay> PreviewDays(string cron, string timeZone, DateTimeOffset from, int days)
    {
        const int MaxOccurrences = 20_000;
        var expression = ParseCron(cron);
        var zone = ParseZone(timeZone);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(from, zone).DateTime);
        var counts = Enumerable.Range(0, days).ToDictionary(i => today.AddDays(i), _ => (Runs: 0, First: (TimeOnly?)null));
        var cursor = from;
        for (var i = 0; i < MaxOccurrences && expression.GetNextOccurrence(cursor, zone) is { } next; i++)
        {
            var local = TimeZoneInfo.ConvertTime(next, zone).DateTime;
            var date = DateOnly.FromDateTime(local);
            if (!counts.TryGetValue(date, out var day))
            {
                break;
            }
            counts[date] = (day.Runs + 1, day.First ?? TimeOnly.FromDateTime(local));
            cursor = next;
        }
        return [.. counts.OrderBy(d => d.Key).Select(d => new ScheduleDay(d.Key, d.Value.Runs, d.Value.First))];
    }

    private static CronExpression ParseCron(string cron)
    {
        try
        {
            return CronExpression.Parse(cron.Trim(), CronFormat.Standard);
        }
        catch (CronFormatException)
        {
            throw new ArgumentException("That schedule isn't a valid five-field cron expression.");
        }
    }

    private static TimeZoneInfo ParseZone(string timeZone) =>
        TimeZoneInfo.TryFindSystemTimeZoneById(timeZone, out var zone)
            ? zone
            : throw new ArgumentException($"Unknown time zone \"{timeZone}\".");

    private Automation Build(string id, string memberId, AutomationRequest request, IReadOnlyList<AutomationRun> runs)
    {
        var name = request.Name.Trim();
        var prompt = request.Prompt.Trim();
        if (name.Length is 0 or > 60)
        {
            throw new ArgumentException("Give the automation a name of up to 60 characters.");
        }
        if (prompt.Length is 0 or > MaxPrompt)
        {
            throw new ArgumentException($"Tell the automation what to do in up to {MaxPrompt:N0} characters.");
        }
        var next = NextOccurrences(request.Cron, request.TimeZone, time.GetUtcNow(), 1);
        if (next.Count == 0)
        {
            throw new ArgumentException("That schedule never runs.");
        }
        if (request.TimeoutMinutes is { } timeout && !TimeoutPresets.Contains(timeout))
        {
            throw new ArgumentException($"A run's time limit is {string.Join(", ", TimeoutPresets)} minutes, or none.");
        }
        return new Automation
        {
            Id = id,
            OwnerId = memberId,
            Name = name,
            Prompt = prompt,
            Cron = request.Cron.Trim(),
            TimeZone = request.TimeZone,
            Enabled = request.Enabled,
            AgentId = string.IsNullOrWhiteSpace(request.AgentId) ? null : request.AgentId,
            ModelProviderId = string.IsNullOrWhiteSpace(request.ModelProviderId) ? null : request.ModelProviderId,
            Reasoning = string.IsNullOrWhiteSpace(request.Reasoning) ? null : request.Reasoning,
            Allowed = Clean(request.Allowed),
            Blocked = Clean(request.Blocked),
            DeviceId = string.IsNullOrWhiteSpace(request.DeviceId) ? null : request.DeviceId.Trim(),
            DeviceTools = string.IsNullOrWhiteSpace(request.DeviceId) ? [] : Clean(request.DeviceTools),
            Sites = string.IsNullOrWhiteSpace(request.DeviceId) ? [] : CleanSites(request.Sites),
            TimeoutMinutes = request.TimeoutMinutes,
            NextRunAt = next[0],
            Runs = runs,
        };
    }

    private static string[] Clean(IReadOnlyList<string>? ids) =>
        [.. (ids ?? []).Select(i => i.Trim()).Where(i => i.Length is > 0 and <= 200).Distinct(StringComparer.OrdinalIgnoreCase).Take(100)];

    // "https://www.Example.com/deals" and "www.example.com" both mean the host www.example.com.
    private static string[] CleanSites(IReadOnlyList<string>? sites) =>
        [.. (sites ?? [])
            .Select(s => s.Trim())
            .Select(s => Uri.TryCreate(s.Contains("://", StringComparison.Ordinal) ? s : "https://" + s, UriKind.Absolute, out var uri) ? uri.Host.ToLowerInvariant() : null)
            .OfType<string>()
            .Where(host => host.Contains('.'))
            .Distinct()
            .Take(50)];

    private Task SaveAsync(Automation automation, CancellationToken ct) =>
        store.SaveAsync(new MemberDocument(Collection, automation.Id, automation.OwnerId, false, time.GetUtcNow(),
            JsonSerializer.Serialize(automation, Json)), ct);

    private static Automation? Read(MemberDocument doc) => JsonSerializer.Deserialize<Automation>(doc.Data, Json);
}
