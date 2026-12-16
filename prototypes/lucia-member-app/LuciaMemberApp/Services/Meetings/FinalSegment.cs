namespace LuciaMemberApp.Services.Meetings;

/// <summary>One speaker-attributed stretch of the final pass; times in seconds from the start.</summary>
public sealed record FinalSegment(double Start, double End, string SpeakerId, string Text);
