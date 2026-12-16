namespace lucia.AgentHost.Meetings;

/// <summary>
/// A speaker the final pass found, with up to 30 seconds of their clearest speech as base64
/// 16 kHz mono PCM16, used to recognize enrolled household voices.
/// </summary>
public sealed record MeetingFinalSpeaker(string Id, string? VoiceSample);
