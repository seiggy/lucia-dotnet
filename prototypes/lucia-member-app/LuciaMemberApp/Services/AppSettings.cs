using System.Text.Json;

namespace LuciaMemberApp.Services;

/// <summary>This device's app settings, in %APPDATA%\LuciaMemberApp\settings.json.</summary>
public sealed class AppSettings
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LuciaMemberApp", "settings.json");

    /// <summary>What the member's other devices call this one; null means the computer or phone name.</summary>
    public string? DeviceName { get; set; }

    /// <summary>The model new chats start with, by id; null means the server's default.</summary>
    public string? DefaultModelId { get; set; }

    /// <summary>The reasoning level new chats start with (low, medium, high, extra-high); null means the model's own.</summary>
    public string? DefaultReasoning { get; set; }

    /// <summary>How wide the in-app browser panel is, in pixels; null means the default.</summary>
    public double? BrowserWidth { get; set; }

    /// <summary>Minimizing or closing the window keeps the app running in the system tray (desktop only).</summary>
    public bool MinimizeToTray { get; set; }

    /// <summary>System, Light, or Dark.</summary>
    public string Theme { get; set; } = "System";

    /// <summary>The shell Lucia uses; null means the platform default, "none" means no shell.</summary>
    public string? Shell { get; set; }

    /// <summary>The code sandbox: hyperlight, container, hyperlight-mcp, server, or off; null picks the best available.</summary>
    public string? Sandbox { get; set; }

    /// <summary>The audio.cpp server for meetings' final pass, such as http://localhost:8080; null means none.</summary>
    public string? TranscriptionEndpoint { get; set; }

    /// <summary>nemotron (diarization plus speaker-tagged ASR) or vibevoice (one joint pass).</summary>
    public string TranscriptionEngine { get; set; } = "nemotron";

    public string DiarizationModel { get; set; } = "nemotron-diar";

    public string AsrModel { get; set; } = "nemotron-asr";

    public string VibeVoiceModel { get; set; } = "vibevoice-asr";

    public static AppSettings Load()
    {
        try
        {
            return File.Exists(FilePath) ? JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), Json) ?? new() : new();
        }
        catch (JsonException)
        {
            return new();
        }
    }

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this, Json));
    }
}
