namespace lucia.Agents.Meetings;

/// <summary>
/// A voice in the meeting. <see cref="ProfileId"/> is set when it matched a household voice profile.
/// </summary>
public sealed class MeetingSpeaker
{
    public required string Id { get; init; }

    public required string Label { get; set; }

    public string? ProfileId { get; init; }
}
