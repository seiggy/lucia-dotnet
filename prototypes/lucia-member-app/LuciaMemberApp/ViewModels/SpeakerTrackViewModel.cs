using Avalonia.Media;

namespace LuciaMemberApp.ViewModels;

/// <summary>A speaker's row in the track list: their color, where they spoke, and how much.</summary>
public sealed class SpeakerTrackViewModel(string label, int index, IReadOnlyList<(double Start, double End)> spans, double duration)
{
    public string Label { get; } = label;

    public IBrush? Brush { get; } = TranscriptLineViewModel.BrushFor(index);

    public IReadOnlyList<(double Start, double End)> Spans { get; } = spans;

    public string TalkTime { get; } = Summary(spans, duration);

    private static string Summary(IReadOnlyList<(double Start, double End)> spans, double duration)
    {
        var seconds = spans.Sum(s => s.End - s.Start);
        return duration > 0 ? $"{TranscriptLineViewModel.Format(seconds)}  ·  {seconds / duration:P0}" : TranscriptLineViewModel.Format(seconds);
    }
}
