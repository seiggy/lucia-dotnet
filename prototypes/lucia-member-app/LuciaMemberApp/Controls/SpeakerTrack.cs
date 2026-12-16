using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace LuciaMemberApp.Controls;

/// <summary>
/// One speaker's lane in a meeting's track list: a colored bar wherever they speak, and the
/// playhead. Clicking a lane seeks there.
/// </summary>
public sealed class SpeakerTrack : Control
{
    public static readonly StyledProperty<IReadOnlyList<(double Start, double End)>?> SpansProperty =
        AvaloniaProperty.Register<SpeakerTrack, IReadOnlyList<(double Start, double End)>?>(nameof(Spans));

    public static readonly StyledProperty<double> DurationProperty = AvaloniaProperty.Register<SpeakerTrack, double>(nameof(Duration), 1);

    public static readonly StyledProperty<double> PositionProperty = AvaloniaProperty.Register<SpeakerTrack, double>(nameof(Position));

    public static readonly StyledProperty<IBrush?> BarProperty = AvaloniaProperty.Register<SpeakerTrack, IBrush?>(nameof(Bar));

    public static readonly StyledProperty<IBrush?> LaneProperty = AvaloniaProperty.Register<SpeakerTrack, IBrush?>(nameof(Lane));

    public static readonly StyledProperty<IBrush?> PlayheadProperty = AvaloniaProperty.Register<SpeakerTrack, IBrush?>(nameof(Playhead));

    public static readonly StyledProperty<System.Windows.Input.ICommand?> SeekCommandProperty =
        AvaloniaProperty.Register<SpeakerTrack, System.Windows.Input.ICommand?>(nameof(SeekCommand));

    static SpeakerTrack()
    {
        AffectsRender<SpeakerTrack>(SpansProperty, DurationProperty, PositionProperty, BarProperty, LaneProperty, PlayheadProperty);
    }

    public SpeakerTrack()
    {
        Cursor = new Cursor(StandardCursorType.Hand);
        Focusable = false;
    }

    public IReadOnlyList<(double Start, double End)>? Spans { get => GetValue(SpansProperty); set => SetValue(SpansProperty, value); }

    public double Duration { get => GetValue(DurationProperty); set => SetValue(DurationProperty, value); }

    public double Position { get => GetValue(PositionProperty); set => SetValue(PositionProperty, value); }

    public IBrush? Bar { get => GetValue(BarProperty); set => SetValue(BarProperty, value); }

    public IBrush? Lane { get => GetValue(LaneProperty); set => SetValue(LaneProperty, value); }

    public IBrush? Playhead { get => GetValue(PlayheadProperty); set => SetValue(PlayheadProperty, value); }

    public System.Windows.Input.ICommand? SeekCommand { get => GetValue(SeekCommandProperty); set => SetValue(SeekCommandProperty, value); }

    protected override Size MeasureOverride(Size availableSize) => new(0, 14);

    public override void Render(DrawingContext context)
    {
        var width = Bounds.Width;
        var height = Bounds.Height;
        var duration = Math.Max(Duration, 0.001);
        var laneHeight = 6.0;
        var laneTop = (height - laneHeight) / 2;
        context.DrawRectangle(Lane, null, new Rect(0, laneTop, width, laneHeight), 3, 3);
        foreach (var (start, end) in Spans ?? [])
        {
            var x = start / duration * width;
            var w = Math.Max(2, (end - start) / duration * width);
            context.DrawRectangle(Bar, null, new Rect(x, 1, Math.Min(w, width - x), height - 2), 3, 3);
        }
        var playhead = Math.Clamp(Position / duration, 0, 1) * width;
        context.DrawRectangle(Playhead, null, new Rect(playhead - 1, 0, 2, height));
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var seconds = Math.Clamp(e.GetPosition(this).X / Math.Max(Bounds.Width, 1), 0, 1) * Duration;
        if (SeekCommand?.CanExecute(seconds) == true)
        {
            SeekCommand.Execute(seconds);
        }
    }
}
