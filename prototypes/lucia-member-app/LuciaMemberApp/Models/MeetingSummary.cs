namespace LuciaMemberApp.Models;

public sealed record MeetingSummary(
    string Id,
    string Title,
    string? Account,
    DateTimeOffset StartedAt,
    DateTimeOffset? EndedAt,
    string Status,
    List<string> Speakers,
    string? Summary)
{
    public string People => Speakers.Count == 0 ? "No one transcribed" : string.Join(", ", Speakers);

    public bool IsInterrupted => Status == "Interrupted";
}
