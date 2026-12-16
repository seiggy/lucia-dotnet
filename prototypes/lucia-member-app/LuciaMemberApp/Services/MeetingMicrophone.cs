#if WINDOWS
using NAudio.Wave;
#endif

namespace LuciaMemberApp.Services;

/// <summary>
/// The default microphone as 16 kHz mono 16-bit PCM, the format Lucia's speech pipeline takes.
/// PROTOTYPE: capture is Windows-only (NAudio); other platforms report it isn't supported.
/// </summary>
public sealed class MeetingMicrophone : IDisposable
{
    public const int SampleRate = 16000;

#if WINDOWS
    private WaveInEvent? _input;

    public static bool IsSupported => WaveInEvent.DeviceCount > 0;

    public void Start(Action<byte[]> onAudio)
    {
        _input = new WaveInEvent { WaveFormat = new WaveFormat(SampleRate, 16, 1), BufferMilliseconds = 100 };
        _input.DataAvailable += (_, e) => onAudio(e.Buffer.AsSpan(0, e.BytesRecorded).ToArray());
        _input.StartRecording();
    }

    public void Stop() => _input?.StopRecording();

    public void Dispose()
    {
        _input?.Dispose();
        _input = null;
    }
#else
    public static bool IsSupported => false;

    public void Start(Action<byte[]> onAudio) => throw new PlatformNotSupportedException("Meeting capture needs the Windows build of this prototype.");

    public void Stop()
    {
    }

    public void Dispose()
    {
    }
#endif
}
