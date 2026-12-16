namespace lucia.AgentHost.Meetings;

/// <summary>
/// A diarized transcript of the whole recording from the device's final pass. It replaces the
/// live transcript. Speaker IDs are the engine's; labels come from voice matching.
/// </summary>
public sealed record MeetingFinalTranscript(string Engine, List<MeetingFinalSegment> Segments, List<MeetingFinalSpeaker> Speakers);
