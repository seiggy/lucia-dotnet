namespace lucia.AgentHost.Meetings;

/// <summary>Edits to a saved meeting. Omitted fields stay as they are; an empty account clears it.</summary>
public sealed record MeetingUpdateRequest(string? Title, string? Account, IReadOnlyList<MeetingSpeakerRename>? Speakers);
