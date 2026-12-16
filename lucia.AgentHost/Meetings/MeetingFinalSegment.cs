namespace lucia.AgentHost.Meetings;

/// <summary>One stretch of speech in a final transcript; times are seconds from the start.</summary>
public sealed record MeetingFinalSegment(double Start, double End, string SpeakerId, string Text);
