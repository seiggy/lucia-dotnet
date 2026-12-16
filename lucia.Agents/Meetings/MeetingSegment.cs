namespace lucia.Agents.Meetings;

/// <summary>One stretch of speech, in seconds from the start of the meeting.</summary>
public sealed record MeetingSegment(double Start, double End, string SpeakerId, string Text);
