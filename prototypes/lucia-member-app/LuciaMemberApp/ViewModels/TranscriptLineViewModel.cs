using Avalonia;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;

namespace LuciaMemberApp.ViewModels;

/// <summary>One transcribed line, tinted per speaker so a conversation reads at a glance.</summary>
public partial class TranscriptLineViewModel(double start, double end, string speakerId, string speaker, int speakerIndex, string text) : ViewModelBase
{
    private static readonly string[] Tones = ["Amber", "Sage", "Info", "Rose", "Fog", "AmberDim"];

    public string SpeakerId { get; } = speakerId;

    public string Speaker { get; } = speaker;

    public bool HasSpeaker => Speaker.Length > 0;

    public string Text { get; } = text;

    public double Start { get; } = start;

    public double End { get; } = end;

    public string Time { get; } = Format(start);

    public IBrush? SpeakerBrush { get; } = BrushFor(speakerIndex);

    /// <summary>The line playing now.</summary>
    [ObservableProperty]
    private bool _isCurrent;

    public static IBrush? BrushFor(int speakerIndex) =>
        Application.Current!.TryGetResource(Tones[speakerIndex % Tones.Length], Application.Current.ActualThemeVariant, out var brush) ? brush as IBrush : null;

    public static string Format(double seconds)
    {
        var time = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return time.TotalHours >= 1 ? time.ToString(@"h\:mm\:ss") : time.ToString(@"m\:ss");
    }
}
