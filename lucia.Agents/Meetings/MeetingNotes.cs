namespace lucia.Agents.Meetings;

public sealed record MeetingNotes(string Summary, IReadOnlyList<string> Outcomes, IReadOnlyList<MeetingNextStep> NextSteps);
