namespace LuciaMemberApp.Services.Meetings;

/// <summary>
/// Writes a meeting's microphone audio to a 16 kHz mono 16-bit WAV in the app's local data, for
/// the final pass and for playback while naming speakers. The file stays on this device and is
/// deleted when the member finishes naming speakers or deletes the meeting.
/// </summary>
public sealed class MeetingRecording : IDisposable
{
    public const int SampleRate = 16000;
    private readonly FileStream _file;
    private readonly Lock _gate = new();
    private long _dataBytes;

    public MeetingRecording(string meetingId)
    {
        Directory.CreateDirectory(Folder);
        Path = PathFor(meetingId);
        _file = new FileStream(Path, FileMode.Create, FileAccess.Write, FileShare.Read);
        WriteHeader(0);
    }

    public static string Folder { get; } = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LuciaMemberApp", "meetings");

    public string Path { get; }

    public static string PathFor(string meetingId) => System.IO.Path.Combine(Folder, $"{meetingId}.wav");

    public static bool Exists(string meetingId) => File.Exists(PathFor(meetingId));

    public static void Delete(string meetingId)
    {
        if (Exists(meetingId))
        {
            File.Delete(PathFor(meetingId));
        }
    }

    public void Write(byte[] pcm)
    {
        lock (_gate)
        {
            _file.Write(pcm);
            _dataBytes += pcm.Length;
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _file.Position = 0;
            WriteHeader(_dataBytes);
            _file.Dispose();
        }
    }

    private void WriteHeader(long dataBytes)
    {
        using var writer = new BinaryWriter(_file, System.Text.Encoding.ASCII, leaveOpen: true);
        writer.Write("RIFF"u8);
        writer.Write((int)(36 + dataBytes));
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)1);
        writer.Write(SampleRate);
        writer.Write(SampleRate * 2);
        writer.Write((short)2);
        writer.Write((short)16);
        writer.Write("data"u8);
        writer.Write((int)dataBytes);
        writer.Flush();
    }
}
