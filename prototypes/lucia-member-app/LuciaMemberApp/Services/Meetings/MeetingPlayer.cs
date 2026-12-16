#if WINDOWS
using NAudio.Wave;
#endif

namespace LuciaMemberApp.Services.Meetings;

/// <summary>
/// Plays a meeting's local recording for naming speakers. PROTOTYPE: playback is Windows-only
/// (NAudio); elsewhere the timeline still shows who spoke when, without sound.
/// </summary>
public sealed class MeetingPlayer : IDisposable
{
#if WINDOWS
    private readonly WaveFileReader _reader;
    private readonly WaveOutEvent _output = new();

    public MeetingPlayer(string path)
    {
        _reader = new WaveFileReader(path);
        _output.Init(_reader);
    }

    public static bool CanPlay => true;

    public double Duration => _reader.TotalTime.TotalSeconds;

    public double Position => _reader.CurrentTime.TotalSeconds;

    public bool IsPlaying => _output.PlaybackState == PlaybackState.Playing;

    public void Play() => _output.Play();

    public void Pause() => _output.Pause();

    public void Seek(double seconds) => _reader.CurrentTime = TimeSpan.FromSeconds(Math.Clamp(seconds, 0, Duration));

    public void Dispose()
    {
        _output.Dispose();
        _reader.Dispose();
    }
#else
    public MeetingPlayer(string path) => Duration = (new FileInfo(path).Length - 44) / 2.0 / MeetingRecording.SampleRate;

    public static bool CanPlay => false;

    public double Duration { get; }

    public double Position { get; private set; }

    public bool IsPlaying => false;

    public void Play()
    {
    }

    public void Pause()
    {
    }

    public void Seek(double seconds) => Position = Math.Clamp(seconds, 0, Duration);

    public void Dispose()
    {
    }
#endif
}
