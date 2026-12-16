namespace LuciaMemberApp.Models;

/// <summary>One transcribed stretch of speech; times are seconds from the start of the meeting.</summary>
public sealed record MeetingLine(double Start, double End, string SpeakerId, string Text);
