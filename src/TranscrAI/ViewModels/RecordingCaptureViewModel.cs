using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TranscrAI.Services;

namespace TranscrAI.ViewModels;

public partial class RecordingCaptureViewModel : ObservableObject
{
    private readonly WindowsAudioCapture _capture;
    private readonly List<CaptureResult> _intervals = [];
    private CaptureInterval? _interval;
    private IDispatcherTimer? _timer;
    private RecordingSource[] _sources = [];
    private DateTimeOffset _createdAt;
    private long _sessionStart;
    private string? _language;
    private bool _canOpenFolder;

    public RecordingCaptureViewModel(WindowsAudioCapture capture, RecordingSetupViewModel setup)
    {
        _capture = capture;
        Setup = setup;
        Setup.PropertyChanged += (_, _) => StartCommand.NotifyCanExecuteChanged();
        Setup.RefreshDevicesCommand.PropertyChanged += (_, _) => StartCommand.NotifyCanExecuteChanged();
    }

    public RecordingSetupViewModel Setup { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsSetup), nameof(ShowsLive), nameof(Status), nameof(TransportLabel),
        nameof(ShowsResume), nameof(HasOpenRecording), nameof(ShowsNewRecording), nameof(IsPreparingNew),
        nameof(IsSelectingSources), nameof(StartLabel), nameof(ShowsSourcesAction), nameof(ShowsFolderAction))]
    [NotifyCanExecuteChangedFor(nameof(StartCommand), nameof(TogglePauseCommand), nameof(StopCommand),
        nameof(ChangeSourcesCommand), nameof(NewRecordingCommand))]
    public partial RecordingPhase Phase { get; private set; }

    [ObservableProperty]
    public partial string? SessionTitle { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMessage))]
    public partial string? Message { get; private set; }

    [ObservableProperty]
    public partial string? Folder { get; private set; }

    [ObservableProperty]
    public partial string? MicrophoneName { get; private set; }

    [ObservableProperty]
    public partial string? OutputName { get; private set; }

    [ObservableProperty]
    public partial double MicrophoneLevel { get; private set; }

    [ObservableProperty]
    public partial double OutputLevel { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DurationText))]
    public partial TimeSpan Duration { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditSetup))]
    [NotifyCanExecuteChangedFor(nameof(StartCommand), nameof(TogglePauseCommand), nameof(StopCommand),
        nameof(ChangeSourcesCommand))]
    public partial bool Busy { get; private set; }

    public bool ShowsSetup => Phase is RecordingPhase.Ready or RecordingPhase.SelectingSources;
    public bool IsPreparingNew => Phase == RecordingPhase.Ready;
    public bool IsSelectingSources => Phase == RecordingPhase.SelectingSources;
    public bool ShowsLive => !ShowsSetup;
    public bool ShowsResume => Phase is RecordingPhase.Capturing or RecordingPhase.Paused;
    public bool ShowsNewRecording => Phase == RecordingPhase.Finished;
    public bool ShowsSourcesAction => Phase == RecordingPhase.Paused;
    public bool ShowsFolderAction => Phase == RecordingPhase.Finished && _canOpenFolder;
    public bool CanEditSetup => !Busy;
    public bool HasMessage => Message is not null;
    public bool HasOpenRecording => Phase is RecordingPhase.Capturing or RecordingPhase.Paused or RecordingPhase.SelectingSources;
    public string DurationText => Duration.ToString(@"hh\:mm\:ss");
    public string TransportLabel => Phase == RecordingPhase.Capturing ? "Pauzeren" : "Hervatten";
    public string StartLabel => IsSelectingSources ? "Met deze bronnen hervatten" : "Opname starten";
    public string Status => Phase switch
    {
        RecordingPhase.SelectingSources => "Kies de bronnen waarmee je wilt hervatten",
        RecordingPhase.Capturing => "Opname loopt",
        RecordingPhase.Paused => "Opname gepauzeerd",
        RecordingPhase.Finished => "Opname gestopt",
        _ => ""
    };

    private bool CanStart() => ShowsSetup && !Busy && !Setup.RefreshDevicesCommand.IsRunning &&
        (Setup.UseMicrophone || Setup.UseSystemAudio) &&
        (!Setup.UseMicrophone || Setup.Microphone is not null) &&
        (!Setup.UseSystemAudio || Setup.Output is not null);

    [RelayCommand(CanExecute = nameof(CanStart))]
    private async Task StartAsync()
    {
        var sources = new List<RecordingSource>(2);
        if (Setup.UseMicrophone && Setup.Microphone is { } microphone)
            sources.Add(new RecordingSource(microphone, false));
        if (Setup.UseSystemAudio && Setup.Output is { } output)
            sources.Add(new RecordingSource(output, true));

        var isNew = Phase == RecordingPhase.Ready;
        if (isNew)
        {
            _intervals.Clear();
            Duration = TimeSpan.Zero;
            _language = Setup.LanguageIndex == 1 ? "en" : "nl";
            SessionTitle = string.IsNullOrWhiteSpace(Setup.Title) ? "Naamloze opname" : Setup.Title.Trim();
            _createdAt = DateTimeOffset.Now;
            _sessionStart = Stopwatch.GetTimestamp();
            Folder = Setup.KeepAudio ? Path.Combine(FileSystem.AppDataDirectory, "Opnames", Guid.NewGuid().ToString("N")) : null;
            _canOpenFolder = false;
            OpenFolderCommand.NotifyCanExecuteChanged();
            OnPropertyChanged(nameof(ShowsFolderAction));
        }

        _sources = sources.ToArray();
        await StartIntervalAsync();
    }

    private bool CanTogglePause() => !Busy && ShowsResume;

    [RelayCommand(CanExecute = nameof(CanTogglePause))]
    private Task TogglePauseAsync() => Phase == RecordingPhase.Capturing
        ? EndIntervalAsync(RecordingPhase.Paused)
        : StartIntervalAsync();

    private bool CanStop() => !Busy && HasOpenRecording;

    [RelayCommand(CanExecute = nameof(CanStop))]
    private Task StopAsync() => EndIntervalAsync(RecordingPhase.Finished);

    private bool CanChangeSources() => !Busy && Phase == RecordingPhase.Paused;

    [RelayCommand(CanExecute = nameof(CanChangeSources))]
    private async Task ChangeSourcesAsync()
    {
        Setup.ShowsRecordingDetails = false;
        Phase = RecordingPhase.SelectingSources;
        await Setup.RefreshDevicesCommand.ExecuteAsync(null);
    }

    private bool CanNewRecording() => Phase == RecordingPhase.Finished;

    [RelayCommand(CanExecute = nameof(CanNewRecording))]
    private void NewRecording()
    {
        Setup.Title = "";
        Setup.KeepAudio = false;
        Setup.ShowsRecordingDetails = true;
        Message = null;
        Phase = RecordingPhase.Ready;
    }

    private bool CanOpenFolder() => _canOpenFolder;

    [RelayCommand(CanExecute = nameof(CanOpenFolder))]
    private async Task OpenFolderAsync()
    {
        if (Folder is null)
            return;

        try
        {
            var folder = await Windows.Storage.StorageFolder.GetFolderFromPathAsync(Folder);
            if (!await Windows.System.Launcher.LaunchFolderAsync(folder))
                Message = "De opnamemap kon niet worden geopend.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or COMException)
        {
            Message = "De opnamemap kon niet worden geopend.";
        }
    }

    // Called after the close confirmation; transport remains disabled while writers close.
    public Task StopForCloseAsync() => CanStop() ? StopAsync() : Task.CompletedTask;

    private async Task StartIntervalAsync()
    {
        Busy = true;
        Message = null;
        try
        {
            var interval = _capture.Start(_sources, Folder, _intervals.Count + 1, _sessionStart);
            _interval = interval;
            if (!await interval.Started)
            {
                var result = await FinishIntervalAsync(interval, stop: false);
                Message = result.Error ?? "De opname kon niet worden gestart.";
                await SaveSessionAsync();
                return;
            }

            MicrophoneName = _sources.FirstOrDefault(source => !source.IsSystemAudio)?.Device.Name;
            OutputName = _sources.FirstOrDefault(source => source.IsSystemAudio)?.Device.Name;
            Phase = RecordingPhase.Capturing;
            await SaveSessionAsync();
            _timer ??= CreateTimer();
            _timer.Start();
        }
        finally
        {
            Busy = false;
        }
    }

    private IDispatcherTimer CreateTimer()
    {
        var timer = Application.Current!.Dispatcher.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(100);
        timer.Tick += OnTimerTick;
        return timer;
    }

    private async void OnTimerTick(object? sender, EventArgs e)
    {
        if (Busy || _interval is not { } interval)
            return;

        if (interval.Completion.IsCompleted)
        {
            await EndIntervalAsync(RecordingPhase.Paused);
            return;
        }

        Duration = TotalDuration() + interval.Elapsed;
        for (var index = 0; index < _sources.Length; index++)
        {
            if (_sources[index].IsSystemAudio)
                OutputLevel = interval.GetLevel(index);
            else
                MicrophoneLevel = interval.GetLevel(index);
        }
    }

    private async Task EndIntervalAsync(RecordingPhase next)
    {
        Busy = true;
        _timer?.Stop();
        MicrophoneLevel = OutputLevel = 0;
        try
        {
            if (_interval is { } interval)
            {
                var result = await FinishIntervalAsync(interval, stop: true);
                Message = result.Error;
            }
            Duration = TotalDuration();
            Phase = next;
            if (next == RecordingPhase.Finished && Message is null)
                Message = Folder is null ? "Audio is niet bewaard." :
                    _intervals.Any(interval => interval.Tracks.Any(track => track.AudioFrames > 0))
                        ? "Audio lokaal bewaard."
                        : "De gekozen bronnen leverden geen audiogegevens.";

            await SaveSessionAsync();
        }
        finally
        {
            Busy = false;
        }
    }

    private async Task<CaptureResult> FinishIntervalAsync(CaptureInterval interval, bool stop)
    {
        try
        {
            var result = await (stop ? interval.StopAsync() : interval.Completion);
            _intervals.Add(result);
            return result;
        }
        finally
        {
            interval.Release();
            _interval = null;
        }
    }

    private TimeSpan TotalDuration() => new(_intervals.Sum(interval => interval.Duration.Ticks));

    private async Task SaveSessionAsync()
    {
        if (Folder is null || !Directory.Exists(Folder))
            return;

        try
        {
            var manifest = new
            {
                Title = SessionTitle,
                Language = _language,
                CreatedAt = _createdAt,
                Finished = Phase == RecordingPhase.Finished,
                Intervals = _intervals
            };
            var path = Path.Combine(Folder, "opname.json");
            var pending = path + ".tmp";
            await using (var stream = File.Create(pending))
                await JsonSerializer.SerializeAsync(stream, manifest);
            File.Move(pending, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            const string text = "De opnamegegevens konden niet worden opgeslagen. Controleer de bestanden in de opnamemap.";
            Message = Message is null ? text : $"{Message} {text}";
        }
        finally
        {
            _canOpenFolder = true;
            OpenFolderCommand.NotifyCanExecuteChanged();
            OnPropertyChanged(nameof(ShowsFolderAction));
        }
    }
}

public enum RecordingPhase
{
    Ready,
    Capturing,
    Paused,
    SelectingSources,
    Finished
}
