namespace lucia.Agents.Meetings;

/// <summary>
/// A meeting a family member recorded: who spoke, what was said, and what came of it.
/// Private to <see cref="MemberId"/>.
/// </summary>
public sealed class Meeting
{
    public required string Id { get; init; }

    public required string MemberId { get; init; }

    public required string Title { get; set; }

    /// <summary>The customer, project, or group the meeting was about.</summary>
    public string? Account { get; set; }

    public DateTime StartedAt { get; init; } = DateTime.UtcNow;

    public DateTime? EndedAt { get; set; }

    public MeetingStatus Status { get; set; } = MeetingStatus.Live;

    public List<MeetingSpeaker> Speakers { get; set; } = [];

    public List<MeetingSegment> Segments { get; set; } = [];

    public MeetingNotes? Notes { get; set; }

    /// <summary>The engine of the final pass that replaced the live transcript, or null for the live transcript.</summary>
    public string? Transcription { get; set; }
}
