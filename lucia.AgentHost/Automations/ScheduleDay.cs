namespace lucia.AgentHost.Automations;

/// <summary>One day of a schedule preview, in the automation's time zone: how many runs and the first one's time.</summary>
public sealed record ScheduleDay(DateOnly Date, int Runs, TimeOnly? First);
