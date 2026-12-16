namespace LuciaMemberApp.Models;

public sealed record MeetingNotesInfo(string Summary, List<string> Outcomes, List<MeetingNextStepInfo> NextSteps);
