namespace LuciaMemberApp.Models;

public sealed record MeetingDetail(
    string Id,
    string Title,
    string? Account,
    DateTimeOffset StartedAt,
    DateTimeOffset? EndedAt,
    string Status,
    List<MeetingSpeakerInfo> Speakers,
    List<MeetingLine> Segments,
    MeetingNotesInfo? Notes,
    string? Transcription = null);
