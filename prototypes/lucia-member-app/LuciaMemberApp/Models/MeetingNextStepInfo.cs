namespace LuciaMemberApp.Models;

public sealed record MeetingNextStepInfo(string Task, string? Owner, string? Due)
{
    public string Detail => string.Join("  ·  ", new[] { Owner, Due is null ? null : $"due {Due}" }.Where(p => p is not null));

    public bool HasDetail => Owner is not null || Due is not null;
}
