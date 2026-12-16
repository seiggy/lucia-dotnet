using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LuciaMemberApp.Models;
using LuciaMemberApp.Services.Meetings;

namespace LuciaMemberApp.ViewModels;

/// <summary>
/// A saved meeting: notes, then a Teams-style track list (a lane per speaker under one playhead)
/// while the recording is still on this device, then the transcript. Clicking a lane or a line
/// seeks there. "Done naming" deletes the recording.
/// </summary>
public partial class MeetingDetailViewModel : ViewModelBase, IDisposable
{
    private readonly MeetingsViewModel _page;
    private readonly DispatcherTimer _tick;
    private MeetingPlayer? _player;

    public MeetingDetailViewModel(MeetingsViewModel page, MeetingDetail meeting)
    {
        _page = page;
        Id = meeting.Id;
        _tick = new DispatcherTimer(TimeSpan.FromMilliseconds(200), DispatcherPriority.Background, (_, _) => Tick());
        Apply(meeting);
        OpenRecording();
    }

    public string Id { get; }

    [ObservableProperty]
    private string _title = string.Empty;

    [ObservableProperty]
    private string _account = string.Empty;

    [ObservableProperty]
    private string _when = string.Empty;

    [ObservableProperty]
    private bool _isInterrupted;

    [ObservableProperty]
    private bool _isEditing;

    [ObservableProperty]
    private string _summary = string.Empty;

    [ObservableProperty]
    private string? _transcription;

    /// <summary>What the final pass is doing, or null when it isn't running.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsImproving))]
    private string? _finalPassStatus;

    [ObservableProperty]
    private string? _finalPassError;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PositionText))]
    private double _position;

    [ObservableProperty]
    private bool _isPlaying;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanImprove))]
    private bool _hasRecording;

    public double Duration { get; private set; } = 1;

    public string PositionText => $"{TranscriptLineViewModel.Format(Position)} / {TranscriptLineViewModel.Format(Duration)}";

    public bool IsImproving => FinalPassStatus is not null;

    public bool CanImprove => HasRecording && _page.CanRunFinalPass;

    public bool CanPlay => MeetingPlayer.CanPlay;

    public string SpeakersBy => Transcription switch
    {
        "nemotron" => "Speakers found by Nemotron",
        "vibevoice" => "Speakers found by VibeVoice",
        null => "Live transcript",
        var engine => $"Transcribed by {engine}",
    };

    public ObservableCollection<string> Outcomes { get; } = [];

    public ObservableCollection<MeetingNextStepInfo> NextSteps { get; } = [];

    public ObservableCollection<MeetingSpeakerViewModel> Speakers { get; } = [];

    public ObservableCollection<TranscriptLineViewModel> Lines { get; } = [];

    public ObservableCollection<SpeakerTrackViewModel> Tracks { get; } = [];

    public bool HasOutcomes => Outcomes.Count > 0;

    public bool HasNextSteps => NextSteps.Count > 0;

    public bool HasAccount => !string.IsNullOrWhiteSpace(Account);

    public bool HasTracks => Tracks.Count > 0;

    partial void OnAccountChanged(string value) => OnPropertyChanged(nameof(HasAccount));

    partial void OnTranscriptionChanged(string? value) => OnPropertyChanged(nameof(SpeakersBy));

    public void Apply(MeetingDetail meeting)
    {
        Title = meeting.Title;
        Account = meeting.Account ?? string.Empty;
        IsInterrupted = meeting.Status == "Interrupted";
        Transcription = meeting.Transcription;
        var started = meeting.StartedAt.ToLocalTime();
        var length = meeting.EndedAt is { } ended ? $"  ·  {TranscriptLineViewModel.Format((ended - meeting.StartedAt).TotalSeconds)}" : string.Empty;
        When = $"{started:dddd, MMM d · h:mm tt}{length}";
        Summary = meeting.Notes?.Summary ?? "Notes are still being written.";

        Outcomes.Clear();
        foreach (var outcome in meeting.Notes?.Outcomes ?? [])
        {
            Outcomes.Add(outcome);
        }
        NextSteps.Clear();
        foreach (var step in meeting.Notes?.NextSteps ?? [])
        {
            NextSteps.Add(step);
        }
        Speakers.Clear();
        foreach (var speaker in meeting.Speakers)
        {
            Speakers.Add(new MeetingSpeakerViewModel(speaker.Id, speaker.Label, speaker.ProfileId is not null));
        }

        // The live transcript has no reliable speakers, so it shows none; the final pass does.
        var showSpeakers = meeting.Transcription is not null;
        Lines.Clear();
        foreach (var segment in meeting.Segments)
        {
            var index = meeting.Speakers.FindIndex(s => s.Id == segment.SpeakerId);
            var label = showSpeakers && index >= 0 ? meeting.Speakers[index].Label : string.Empty;
            Lines.Add(new TranscriptLineViewModel(segment.Start, segment.End, segment.SpeakerId, label, Math.Max(index, 0), segment.Text));
        }

        Duration = Math.Max(Duration, meeting.Segments.Select(s => s.End).DefaultIfEmpty(1).Max());
        Tracks.Clear();
        if (showSpeakers)
        {
            for (var i = 0; i < meeting.Speakers.Count; i++)
            {
                var id = meeting.Speakers[i].Id;
                var spans = meeting.Segments.Where(s => s.SpeakerId == id).Select(s => (s.Start, s.End)).ToList();
                Tracks.Add(new SpeakerTrackViewModel(meeting.Speakers[i].Label, i, spans, Duration));
            }
        }
        OnPropertyChanged(nameof(HasOutcomes));
        OnPropertyChanged(nameof(HasNextSteps));
        OnPropertyChanged(nameof(HasTracks));
        OnPropertyChanged(nameof(Duration));
        OnPropertyChanged(nameof(PositionText));
    }

    private void OpenRecording()
    {
        HasRecording = MeetingRecording.Exists(Id);
        if (!HasRecording)
        {
            return;
        }
        try
        {
            _player = new MeetingPlayer(MeetingRecording.PathFor(Id));
            Duration = Math.Max(1, _player.Duration);
            OnPropertyChanged(nameof(Duration));
            OnPropertyChanged(nameof(PositionText));
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or FormatException)
        {
            _player = null;
        }
    }

    private void Tick()
    {
        if (_player is null)
        {
            return;
        }
        Position = _player.Position;
        IsPlaying = _player.IsPlaying;
        if (!IsPlaying)
        {
            _tick.Stop();
        }
        MarkCurrentLine();
    }

    private void MarkCurrentLine()
    {
        foreach (var line in Lines)
        {
            line.IsCurrent = Position >= line.Start && Position < Math.Max(line.End, line.Start + 0.5);
        }
    }

    [RelayCommand]
    private void PlayPause()
    {
        if (_player is null)
        {
            return;
        }
        if (_player.IsPlaying)
        {
            _player.Pause();
        }
        else
        {
            _player.Play();
            _tick.Start();
        }
        IsPlaying = _player.IsPlaying;
    }

    [RelayCommand]
    private void Seek(double seconds)
    {
        _player?.Seek(seconds);
        Position = _player?.Position ?? seconds;
        MarkCurrentLine();
    }

    [RelayCommand]
    private void SeekToLine(TranscriptLineViewModel line) => Seek(line.Start);

    [RelayCommand]
    private void Edit() => IsEditing = true;

    [RelayCommand]
    private Task SaveAsync() => _page.SaveAsync(this, async client =>
    {
        var saved = await client.UpdateMeetingAsync(
            Id, Title, Account, Speakers.Select(s => new MeetingSpeakerInfo(s.Id, s.Label, null)));
        Apply(saved);
        IsEditing = false;
    });

    [RelayCommand]
    private Task ImproveAsync(string? engine) => _page.ImproveAsync(this, engine);

    /// <summary>The speakers are named: the recording is no longer needed, so it's deleted.</summary>
    [RelayCommand]
    private void DoneNaming()
    {
        ReleaseRecording();
        MeetingRecording.Delete(Id);
        HasRecording = false;
    }

    [RelayCommand]
    private Task DeleteAsync() => _page.DeleteAsync(this);

    public void ReleaseRecording()
    {
        _tick.Stop();
        _player?.Dispose();
        _player = null;
        IsPlaying = false;
    }

    public void Dispose() => ReleaseRecording();
}
