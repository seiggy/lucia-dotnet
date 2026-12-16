using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace LuciaMemberApp.Services.Meetings;

/// <summary>
/// The meeting final pass on an audio.cpp server (local or remote): the whole recording is
/// diarized and transcribed in one go, so a speaker keeps one label across the meeting.
/// nemotron: Nemotron 3 Diarization (its frame probabilities) drives Nemotron ASR's masked
/// multitalker mode. vibevoice: VibeVoice-ASR's joint pass, minus its sound tags.
/// </summary>
public sealed partial class AudioCppFinalPass(AppSettings settings)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public bool IsConfigured => Uri.TryCreate(settings.TranscriptionEndpoint, UriKind.Absolute, out _);

    public string Engine => settings.TranscriptionEngine;

    /// <summary>The models the selected engine needs, and which of them the server doesn't have loaded.</summary>
    public async Task<(IReadOnlyList<string> Needed, IReadOnlyList<string> Missing)> CheckAsync(string? engine = null, CancellationToken ct = default)
    {
        using var http = Http();
        using var models = await JsonDocument.ParseAsync(await http.GetStreamAsync("v1/models", ct), cancellationToken: ct);
        var loaded = models.RootElement.GetProperty("data").EnumerateArray()
            .Where(m => !m.TryGetProperty("loaded", out var l) || l.GetBoolean())
            .Select(m => m.GetProperty("id").GetString()).ToHashSet();
        var needed = Needed(engine ?? settings.TranscriptionEngine);
        return (needed, [.. needed.Where(n => !loaded.Contains(n))]);
    }

    public async Task<IReadOnlyList<FinalSegment>> RunAsync(string wavPath, IProgress<string> progress, CancellationToken ct, string? engine = null)
    {
        engine ??= settings.TranscriptionEngine;
        var (_, missing) = await CheckAsync(engine, ct);
        if (missing.Count > 0)
        {
            throw new InvalidOperationException($"The transcription server doesn't have {string.Join(" and ", missing)} loaded. Load them in audio.cpp, or change the model names in Settings.");
        }

        using var http = Http();
        progress.Report("Sending the recording to the transcription server…");
        var audio = await UploadAsync(http, File.OpenRead(wavPath), "meeting.wav", ct);
        var duration = (new FileInfo(wavPath).Length - 44) / 2.0 / MeetingRecording.SampleRate;
        return engine == "vibevoice"
            ? await VibeVoiceAsync(http, audio, duration, progress, ct)
            : await NemotronAsync(http, audio, progress, ct);
    }

    private async Task<IReadOnlyList<FinalSegment>> NemotronAsync(HttpClient http, string audio, IProgress<string> progress, CancellationToken ct)
    {
        progress.Report("Telling voices apart across the whole meeting…");
        using var diar = await PostAsync(http, "v1/tasks/run", new
        {
            model = settings.DiarizationModel,
            request = new { audio, options = new { speaker_threshold = 0.3, speaker_pad_frames = 10, return_frame_probabilities = true } },
        }, ct);
        var probabilities = diar.RootElement.GetProperty("artifacts").EnumerateArray()
            .FirstOrDefault(a => a.GetProperty("id").GetString() == "speaker_probabilities");
        if (probabilities.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidOperationException("The diarization model didn't return speaker probabilities.");
        }
        var probabilitiesPath = await UploadAsync(http, new MemoryStream(Convert.FromBase64String(probabilities.GetProperty("payload").GetString()!)), "speaker_probabilities.safetensors", ct);

        progress.Report("Transcribing each speaker…");
        using var asr = await PostAsync(http, "v1/audio/transcriptions/details", new
        {
            model = settings.AsrModel,
            audio,
            options = new { speaker_probabilities = probabilitiesPath, speaker_mode = "masked" },
        }, ct);
        return Turns(asr.RootElement, sampleRate: null);
    }

    private async Task<IReadOnlyList<FinalSegment>> VibeVoiceAsync(HttpClient http, string audio, double duration, IProgress<string> progress, CancellationToken ct)
    {
        progress.Report("Transcribing and telling voices apart (VibeVoice)…");
        using var result = await PostAsync(http, "v1/audio/transcriptions/details", new { model = settings.VibeVoiceModel, audio }, ct);
        // audio.cpp reports VibeVoice turns in its 24 kHz frame while labelling them 16 kHz.
        var reported = result.RootElement.TryGetProperty("sample_rate", out var r) ? r.GetInt32() : 16000;
        var lastEnd = result.RootElement.GetProperty("speaker_turns").EnumerateArray().Select(t => t.GetProperty("end_sample").GetDouble()).DefaultIfEmpty(0).Max();
        var rate = lastEnd / reported > duration * 1.2 ? 24000 : reported;
        return Turns(result.RootElement, rate);
    }

    private static List<FinalSegment> Turns(JsonElement result, int? sampleRate)
    {
        var rate = (double)(sampleRate ?? (result.TryGetProperty("sample_rate", out var r) ? r.GetInt32() : 16000));
        return [.. result.GetProperty("speaker_turns").EnumerateArray()
            .Select(t => new FinalSegment(
                t.GetProperty("start_sample").GetDouble() / rate,
                t.GetProperty("end_sample").GetDouble() / rate,
                t.GetProperty("speaker_id").GetString() ?? string.Empty,
                SoundTag().Replace(t.TryGetProperty("text", out var text) ? text.GetString() ?? string.Empty : string.Empty, string.Empty).Trim()))
            .Where(s => s.SpeakerId.Length > 0 && s.Text.Length > 0)
            .OrderBy(s => s.Start)];
    }

    private IReadOnlyList<string> Needed(string engine) => engine == "vibevoice"
        ? [settings.VibeVoiceModel]
        : [settings.DiarizationModel, settings.AsrModel];

    private static async Task<string> UploadAsync(HttpClient http, Stream content, string name, CancellationToken ct)
    {
        await using (content)
        {
            using var body = new StreamContent(content);
            body.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            using var request = new HttpRequestMessage(HttpMethod.Post, "v1/ui/upload") { Content = body };
            request.Headers.Add("X-AudioCpp-Filename", name);
            using var response = await http.SendAsync(request, ct);
            using var json = await Parse(response, ct);
            return json.RootElement.GetProperty("path").GetString()!;
        }
    }

    private static async Task<JsonDocument> PostAsync(HttpClient http, string path, object body, CancellationToken ct)
    {
        using var response = await http.PostAsJsonAsync(path, body, Json, ct);
        return await Parse(response, ct);
    }

    private static async Task<JsonDocument> Parse(HttpResponseMessage response, CancellationToken ct)
    {
        var text = await response.Content.ReadAsStringAsync(ct);
        JsonDocument json;
        try
        {
            json = JsonDocument.Parse(text);
        }
        catch (JsonException)
        {
            throw new InvalidOperationException($"The transcription server answered {(int)response.StatusCode} {response.ReasonPhrase}.");
        }
        if (!response.IsSuccessStatusCode || json.RootElement.TryGetProperty("error", out _))
        {
            var message = json.RootElement.TryGetProperty("error", out var e) && e.TryGetProperty("message", out var m) ? m.GetString() : response.ReasonPhrase;
            json.Dispose();
            throw new InvalidOperationException($"The transcription server couldn't do it: {message}");
        }
        return json;
    }

    private HttpClient Http() => new(LocalCertificatePins.CreateHandler())
    {
        BaseAddress = new Uri(settings.TranscriptionEndpoint!.TrimEnd('/') + "/"),
        Timeout = TimeSpan.FromMinutes(30),
    };

    [GeneratedRegex(@"\[[^\]]*\]")]
    private static partial Regex SoundTag();
}
