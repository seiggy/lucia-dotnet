using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Text.Json;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LuciaMemberApp.Models;
using LuciaMemberApp.Services;
using LuciaMemberApp.Services.Meetings;

namespace LuciaMemberApp.ViewModels;

/// <summary>
/// Record a meeting from this computer's microphone. Lucia transcribes it live, tells speakers
/// apart, writes notes when it ends, and keeps it searchable. Audio is never stored.
/// </summary>
public partial class MeetingsViewModel(ShellViewModel shell) : PageViewModel(shell)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly Stopwatch _clock = new();
    private DispatcherTimer? _tick;
    private MeetingMicrophone? _microphone;
    private MeetingLiveConnection? _live;
    private MeetingRecording? _recording;

    public override string Title => "Meetings";

    public override string Description => "Record a meeting. Lucia transcribes it, tells speakers apart, and writes the notes. Audio is never kept.";

    public override string IconKey => "IconMic";

    public bool CanRecord { get; } = MeetingMicrophone.IsSupported;

    public ObservableCollection<MeetingSummary> Items { get; } = [];

    public ObservableCollection<TranscriptLineViewModel> LiveLines { get; } = [];

    public bool IsEmpty => !IsBusy && Items.Count == 0;

    public string EmptyText => string.IsNullOrWhiteSpace(Query) ? "No meetings yet." : $"Nothing matches \"{Query}\".";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EmptyText))]
    private string _query = string.Empty;

    [ObservableProperty]
    private string _newTitle = string.Empty;

    [ObservableProperty]
    private string _newAccount = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStartShown), nameof(IsLiveShown))]
    private bool _isRecording;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStartShown), nameof(IsLiveShown))]
    private bool _isFinishing;

    [ObservableProperty]
    private string _liveTitle = string.Empty;

    [ObservableProperty]
    private string _elapsed = "0:00";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStartShown), nameof(IsDetailShown))]
    private MeetingDetailViewModel? _selected;

    [ObservableProperty]
    private MeetingSummary? _selectedItem;

    public bool IsLiveShown => IsRecording || IsFinishing;

    public bool IsDetailShown => !IsLiveShown && Selected is not null;

    public bool IsStartShown => !IsLiveShown && Selected is null;

    public bool HasLiveLines => LiveLines.Count > 0;

    protected override async Task LoadAsync()
    {
        var items = await Client.GetMeetingsAsync(Query);
        Items.Clear();
        foreach (var item in items)
        {
            Items.Add(item);
        }
        OnPropertyChanged(nameof(IsEmpty));
    }

    partial void OnSelectedItemChanged(MeetingSummary? value)
    {
        if (value is not null && value.Id != Selected?.Id)
        {
            _ = RunAsync(async () => Selected = new MeetingDetailViewModel(this, await Client.GetMeetingAsync(value.Id)));
        }
    }

    [RelayCommand]
    private void NewMeeting()
    {
        SelectedItem = null;
        Selected = null;
    }

    [RelayCommand]
    private Task StartAsync() => RunAsync(async () =>
    {
        if (!CanRecord)
        {
            throw new LuciaApiException("No microphone found. Plug one in, then try again.");
        }

        var socket = await Client.ConnectMeetingAsync();
        var live = new MeetingLiveConnection(socket);
        string meetingId;
        try
        {
            meetingId = await live.StartAsync(Blank(NewTitle), Blank(NewAccount), CancellationToken.None);
        }
        catch
        {
            await live.DisposeAsync();
            throw;
        }

        _live = live;
        LiveTitle = Blank(NewTitle) ?? "Untitled meeting";
        LiveLines.Clear();
        OnPropertyChanged(nameof(HasLiveLines));
        SelectedItem = null;
        Selected = null;
        IsRecording = true;
        Badge = 1;
        _clock.Restart();
        _tick = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => Elapsed = TranscriptLineViewModel.Format(_clock.Elapsed.TotalSeconds));
        _tick.Start();
        _microphone = new MeetingMicrophone();
        // Kept on this device for the final pass and for naming speakers; deleted on Done naming.
        var recording = _recording = new MeetingRecording(meetingId);
        _microphone.Start(pcm =>
        {
            live.Enqueue(pcm);
            recording.Write(pcm);
        });
        _ = ListenAsync(live);
    });

    [RelayCommand]
    private async Task StopAsync()
    {
        if (_live is null || IsFinishing)
        {
            return;
        }
        IsFinishing = true;
        StopCapture();
        try
        {
            await _live.StopAsync(CancellationToken.None);
        }
        catch (Exception ex) when (ex is System.Net.WebSockets.WebSocketException or InvalidOperationException)
        {
            // The listener reports the dropped connection.
        }
    }

    private async Task ListenAsync(MeetingLiveConnection live)
    {
        MeetingDetail? completed = null;
        try
        {
            while (await live.ReceiveAsync(CancellationToken.None) is { } message)
            {
                switch (message.GetProperty("type").GetString())
                {
                    case "segment":
                        var segment = message.GetProperty("segment").Deserialize<MeetingLine>(Json)!;
                        var speaker = message.GetProperty("speaker").Deserialize<MeetingSpeakerInfo>(Json)!;
                        Dispatcher.UIThread.Post(() => AddLiveLine(segment, speaker));
                        break;
                    case "completed":
                        completed = message.GetProperty("meeting").Deserialize<MeetingDetail>(Json);
                        break;
                    case "error":
                        var error = message.GetProperty("error").GetString();
                        Dispatcher.UIThread.Post(() => Error = error);
                        break;
                }
            }
        }
        catch (Exception ex) when (ex is System.Net.WebSockets.WebSocketException or JsonException or OperationCanceledException)
        {
            // Handled below: whatever Lucia received is saved as an interrupted meeting.
        }

        await live.DisposeAsync();
        await Dispatcher.UIThread.InvokeAsync(async () =>
        {
            StopCapture();
            _live = null;
            IsRecording = false;
            IsFinishing = false;
            Badge = 0;
            if (completed is null)
            {
                Error ??= "The connection to Lucia dropped. What it heard so far is saved below.";
            }
            await RefreshAsync();
            if (completed is not null)
            {
                var detail = Selected = new MeetingDetailViewModel(this, completed);
                SelectedItem = Items.FirstOrDefault(i => i.Id == completed.Id);
                if (detail.CanImprove)
                {
                    _ = ImproveAsync(detail, null);
                }
            }
        });
    }

    private void AddLiveLine(MeetingLine segment, MeetingSpeakerInfo speaker)
    {
        var ids = LiveLines.Select(l => l.SpeakerId).Distinct().ToList();
        var index = ids.IndexOf(speaker.Id) is var i and >= 0 ? i : ids.Count;
        // Live lines carry no speaker: who said what comes from the final pass.
        LiveLines.Add(new TranscriptLineViewModel(segment.Start, segment.End, speaker.Id, string.Empty, index, segment.Text));
        OnPropertyChanged(nameof(HasLiveLines));
    }

    private void StopCapture()
    {
        _tick?.Stop();
        _clock.Stop();
        _microphone?.Stop();
        _microphone?.Dispose();
        _microphone = null;
        _recording?.Dispose();
        _recording = null;
    }

    public Task SaveAsync(MeetingDetailViewModel meeting, Func<LuciaClient, Task> save) => RunAsync(async () =>
    {
        await save(Client);
        await LoadAsync();
        SelectedItem = Items.FirstOrDefault(i => i.Id == meeting.Id);
    });

    public bool CanRunFinalPass => Shell.FinalPass.IsConfigured;

    /// <summary>
    /// Runs the final pass on the local recording and hands the result to Lucia, which names enrolled
    /// voices and rewrites the notes. Runs on its own after a meeting when an endpoint is set.
    /// </summary>
    public async Task ImproveAsync(MeetingDetailViewModel meeting, string? engine)
    {
        if (meeting.IsImproving)
        {
            return;
        }
        meeting.FinalPassError = null;
        meeting.FinalPassStatus = "Starting the final pass…";
        try
        {
            var path = MeetingRecording.PathFor(meeting.Id);
            var progress = new Progress<string>(status => meeting.FinalPassStatus = status);
            var segments = await Task.Run(() => Shell.FinalPass.RunAsync(path, progress, CancellationToken.None, engine));
            if (segments.Count == 0)
            {
                throw new InvalidOperationException("The transcription server didn't hear any speech in the recording.");
            }
            meeting.FinalPassStatus = "Recognizing voices and rewriting the notes…";
            var samples = await Task.Run(() => VoiceSamples.From(path, segments));
            var saved = await Client.ApplyFinalTranscriptAsync(meeting.Id, engine ?? Shell.FinalPass.Engine, segments, samples);
            meeting.Apply(saved);
            await LoadAsync();
        }
        catch (LuciaAuthException)
        {
            Shell.SignOut("This device is no longer signed in. Pair it again or sign in.");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            meeting.FinalPassError = ex is HttpRequestException
                ? $"Couldn't reach the transcription server: {ex.Message}"
                : ex.Message;
        }
        finally
        {
            meeting.FinalPassStatus = null;
        }
    }

    partial void OnSelectedChanged(MeetingDetailViewModel? oldValue, MeetingDetailViewModel? newValue) => oldValue?.ReleaseRecording();

    public Task DeleteAsync(MeetingDetailViewModel meeting) => RunAsync(async () =>
    {
        await Client.DeleteMeetingAsync(meeting.Id);
        meeting.ReleaseRecording();
        MeetingRecording.Delete(meeting.Id);
        Selected = null;
        SelectedItem = null;
        await LoadAsync();
    });

    private static string? Blank(string value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
