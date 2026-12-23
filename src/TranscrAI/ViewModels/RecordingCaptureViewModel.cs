using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TranscrAI.Services;

namespace TranscrAI.ViewModels;

public partial class RecordingCaptureViewModel : ObservableObject
{
    private readonly IAudioCapture _capture;
    private readonly LocalRecordings _recordings;
    private readonly List<CaptureResult> _intervals = [];
    private readonly LiveTranscript _segments = [];
    public LiveTranscript Passages => _segments;
    private readonly Dictionary<string, SpeechCursor?> _positions = [];
    private readonly LocalTranscription _transcription;
    private ICaptureInterval? _interval;
    private IDispatcherTimer? _timer;
    private RecordingSource[] _sources = [];
    private DateTimeOffset _createdAt;
    private long _sessionStart;
    private string? _language;
    private SpeechModelOption? _sessionModel;
    private Vocabulary? _sessionWords;
    private Guid? _vocabularyProject;
    private readonly TranscriptAnalysis _analysis;
    private bool _labelSpeakers;
    private CancellationTokenSource? _speakerCancellation;

    [ObservableProperty]
    public partial bool AnalyzingSpeakers { get; private set; }

    [RelayCommand]
    private void SkipSpeakers()
    {
        if (_speakerCancellation is null)
            return;
        _speakerCancellation.Cancel();
        TranscriptStatus = "Analyse stoppen…";
    }
    private bool _canOpenFolder;
#if ANDROID
    private readonly PhoneTransferViewModel _transfer;
#endif
    private bool _keepAudio;
    private bool _startedByTeams;
    private long _lastCheck;
    private Task _transcribing = Task.CompletedTask;

    public RecordingCaptureViewModel(IAudioCapture capture, LocalRecordings recordings,
        RecordingSetupViewModel setup, LocalTranscription transcription, TranscriptAnalysis analysis,
#if WINDOWS
        ModelsViewModel models, RecordingSetupViewModel callSetup)
#else
        SpeechModelViewModel speechModel, PhoneTransferViewModel transfer)
#endif
    {
        _analysis = analysis;
        _capture = capture;
        _recordings = recordings;
        _transcription = transcription;
#if WINDOWS
        Models = models;
        Model = models.Speech;
        ManualSetup = setup;
        CallSetup = callSetup;
        ObserveSetup(callSetup);
#else
        _transfer = transfer;
        Model = speechModel;
        Setup = setup;
#endif
        StartCommand.CanExecuteChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(StartHint));
            OnPropertyChanged(nameof(HasStartHint));
        };
        ObserveSetup(setup);
        Model.Speakers.InstallCommand.PropertyChanged += (_, _) => StartCommand.NotifyCanExecuteChanged();
        Model.PropertyChanged += (_, _) => StartCommand.NotifyCanExecuteChanged();
    }

    private void ObserveSetup(RecordingSetupViewModel setup)
    {
        setup.PropertyChanged += (_, _) => StartCommand.NotifyCanExecuteChanged();
        setup.RefreshDevicesCommand.PropertyChanged += (_, _) => StartCommand.NotifyCanExecuteChanged();
    }

#if WINDOWS
    public RecordingSetupViewModel ManualSetup { get; }
    public RecordingSetupViewModel CallSetup { get; }
    public RecordingSetupViewModel Setup => IsTeamsRecording ? CallSetup : ManualSetup;
    public bool ShowsManualSources => !IsTeamsRecording;
#else
    public RecordingSetupViewModel Setup { get; }
#endif
    public SpeechModelViewModel Model { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTranscriptStatus))]
    public partial string? TranscriptStatus { get; private set; }

    public bool HasTranscriptStatus => !string.IsNullOrEmpty(TranscriptStatus);

    [ObservableProperty]
    public partial bool TranscriptSaved { get; private set; }

    public string AudioPolicy => _keepAudio ? "Audio bewaren" : "Audio tijdelijk";
    public string? SessionModelName => _sessionModel is null ? null :
        $"{_sessionModel.Name} · {(_language switch { "en" => "Engels", "nl" => "Nederlands", _ => "Automatische taalherkenning" })}";

    [ObservableProperty]
#if WINDOWS
    [NotifyPropertyChangedFor(nameof(Setup), nameof(ShowsManualSources), nameof(CanDictate))]
#endif
    [NotifyPropertyChangedFor(nameof(ShowsSetup), nameof(ShowsLive), nameof(IsTeamsRecording), nameof(Status), nameof(TransportLabel),
        nameof(ShowsResume), nameof(HasOpenRecording), nameof(ShowsNewRecording), nameof(IsPreparingNew),
        nameof(IsSelectingSources), nameof(StartLabel), nameof(RecordingLabel), nameof(ShowsSourcesAction), nameof(ShowsFolderAction),
        nameof(IsCapturing), nameof(RecordingBreadcrumb), nameof(IsRecordingOrFinishing))]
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
#if WINDOWS
    [NotifyPropertyChangedFor(nameof(CanDictate))]
#endif
    [NotifyPropertyChangedFor(nameof(CanEditSetup), nameof(RecordingLabel), nameof(IsRecordingOrFinishing))]
    [NotifyCanExecuteChangedFor(nameof(StartCommand), nameof(TogglePauseCommand), nameof(StopCommand),
        nameof(ChangeSourcesCommand), nameof(NewRecordingCommand))]
    public partial bool Busy { get; private set; }

    public bool ShowsSetup => Phase is RecordingPhase.Ready or RecordingPhase.SelectingSources;
    public bool IsCapturing => Phase == RecordingPhase.Capturing;
    public string RecordingBreadcrumb => IsPreparingNew ? "Nieuwe opname" : $"Opname / {SessionTitle}";
    public bool IsPreparingNew => Phase == RecordingPhase.Ready;
    public bool IsSelectingSources => Phase == RecordingPhase.SelectingSources;
    public bool ShowsLive => !ShowsSetup;
    public bool ShowsResume => Phase is RecordingPhase.Capturing or RecordingPhase.Paused;
    public bool ShowsNewRecording => Phase == RecordingPhase.Finished;
    public bool ShowsSourcesAction => Phase == RecordingPhase.Paused;
    public bool ShowsFolderAction => Phase == RecordingPhase.Finished && _canOpenFolder;
    public bool CanEditSetup => !Busy;
    public bool HasMessage => Message is not null;
    public bool IsTeamsRecording => _startedByTeams && HasOpenRecording;
    public bool HasOpenRecording => Phase is RecordingPhase.Capturing or RecordingPhase.Paused or RecordingPhase.SelectingSources;
    // Keep the shortcut available while the user can still skip optional processing.
    public bool IsRecordingOrFinishing => HasOpenRecording || (Busy && Phase == RecordingPhase.Finished
#if WINDOWS
        && !Dictating
#endif
    );
    public string DurationText => Duration.ToString(@"hh\:mm\:ss");
    public string TransportLabel => Phase == RecordingPhase.Capturing ? "Pauzeren" : "Hervatten";
    public string StartLabel => IsSelectingSources ? "Met deze bronnen hervatten" : "Opname starten";
    public string RecordingLabel => IsRecordingOrFinishing ? "Naar opname" : "Nieuwe opname";
    public string Status => Phase switch
    {
        RecordingPhase.SelectingSources => "Opname gepauzeerd",
        RecordingPhase.Capturing when IsTeamsRecording => "Teams-opname loopt",
        RecordingPhase.Capturing => "Opname loopt",
        RecordingPhase.Paused => "Opname gepauzeerd",
        RecordingPhase.Finished => "Opname gestopt",
        _ => ""
    };

    public string? StartHint
    {
        get
        {
            if (!ShowsSetup)
                return null;
#if WINDOWS
            if (Busy && Dictating)
                return "Microfoon in gebruik voor dictatie.";
#endif
            if (Busy)
                return "Opname voorbereiden…";
#if ANDROID
            if (Model.NeedsDownload)
                return Model.Status;
#endif
#if WINDOWS
            if (Setup.Discovering)
#else
            if (Setup.RefreshDevicesCommand.IsRunning)
#endif
                return "Audiobronnen zoeken…";
            if (!Setup.UseMicrophone && !Setup.UseSystemAudio)
                return "Schakel minstens één audiobron in.";
            if (!Setup.HasRecordingAccess)
                return "Geef TranscrAI microfoontoegang om te starten.";
            if ((Setup.UseMicrophone && Setup.Microphone is null) || (Setup.UseSystemAudio && Setup.Output is null))
                return OperatingSystem.IsAndroid() ? "Kies een beschikbare audiobron."
                    : "Kies een apparaat voor elke actieve bron of vernieuw de audiobronnen.";
            if (Model.Speakers.InstallCommand.IsRunning)
                return "Sprekermodellen downloaden…";
            if (IsSelectingSources || Model.IsReady)
                return null;
            return Model.Status;
        }
    }

    public bool HasStartHint => StartHint is not null;
    private bool CanStart() => ShowsSetup && !HasStartHint;

    [RelayCommand(CanExecute = nameof(CanStart))]
    private Task StartAsync() => StartRecordingAsync(Setup.Sources(), null);

#if WINDOWS
    public ModelsViewModel Models { get; }
    private NotebookProject? _manualWords;
    public string VocabularyLabel => _manualWords is null ? ProjectVocabulary.General : $"Project: {_manualWords.Title}";

    [RelayCommand]
    private async Task ChooseVocabularyAsync()
    {
        var (accepted, project) = await ProjectVocabulary.ChooseAsync();
        if (accepted && IsPreparingNew && !Busy)
        {
            _manualWords = project;
            OnPropertyChanged(nameof(VocabularyLabel));
        }
    }

    private bool _correctGrammar;
    private CancellationTokenSource? _grammarCancellation;

    [ObservableProperty]
    public partial bool CorrectingGrammar { get; private set; }

    [RelayCommand]
    private void SkipGrammar() => _grammarCancellation?.Cancel();

    private async Task<TranscriptSegment[]> CorrectGrammarAsync(TranscriptDocument document)
    {
        using var cancellation = _grammarCancellation = new CancellationTokenSource();
        CorrectingGrammar = true;
        var savedStatus = TranscriptStatus;
        try
        {
            var (result, message) = await Models.CorrectAsync(document.Segments, document.Language,
                status => TranscriptStatus = status, cancellation.Token, _sessionWords);
            if (result is { Changed: > 0 })
            {
                await _recordings.SaveTranscriptAsync(Folder!, document with
                {
                    Revision = Guid.NewGuid(), Segments = result.Segments
                });
            }
            TranscriptStatus = $"{savedStatus} {message}";
            return result?.Segments ?? document.Segments;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            TranscriptStatus = "Correcties niet opgeslagen. Het oorspronkelijke transcript is bewaard. Controleer de vrije ruimte.";
            return document.Segments;
        }
        finally
        {
            _grammarCancellation = null;
            CorrectingGrammar = false;
        }
    }

    internal async Task StartTeamsAsync(RecordingSource[] sources)
    {
        if (Busy || HasOpenRecording || !Model.IsReady || sources.Length == 0)
            return;

        // A final WebView edit can precede its change notification.
        if (Notes is { } notes && !await notes.FlushAsync())
        {
            Message = "Vorige notities niet opgeslagen. Probeer opnieuw bij Mijn notities.";
            return;
        }
        if (Busy || HasOpenRecording || !Model.IsReady)
            return;
        if (Phase == RecordingPhase.Finished)
            NewRecording();
        CallSetup.SetCallSources(sources);
        await StartRecordingAsync(sources, $"Teams-gesprek {DateTime.Now:dd-MM-yyyy HH.mm}");
    }
#endif

    private async Task StartRecordingAsync(RecordingSource[] sources, string? teamsTitle)
    {
        if (Phase == RecordingPhase.Ready)
        {
            _startedByTeams = teamsTitle is not null;
            _intervals.Clear();
            _segments.Clear();
            _positions.Clear();
            TranscriptStatus = null;
            TranscriptSaved = false;
            Duration = TimeSpan.Zero;
            _language = Model.Language;
            _labelSpeakers = Model.Speakers.Enabled && Model.Speakers.Ready;
#if WINDOWS
            _correctGrammar = Models.GrammarEnabled;
            _vocabularyProject = _startedByTeams ? null : _manualWords?.Id;
#endif
            _sessionModel = Model.SelectedModel;
            OnPropertyChanged(nameof(SessionModelName));
            SessionTitle = teamsTitle ?? (string.IsNullOrWhiteSpace(Setup.Title) ? "Naamloze opname" : Setup.Title.Trim());
            _createdAt = DateTimeOffset.Now;
            _sessionStart = Stopwatch.GetTimestamp();
            _keepAudio = !_startedByTeams && Setup.KeepAudio;
            OnPropertyChanged(nameof(AudioPolicy));
            Folder = _recordings.NewFolder();
            _canOpenFolder = false;
            OpenFolderCommand.NotifyCanExecuteChanged();
            OnPropertyChanged(nameof(ShowsFolderAction));
        }

        _sources = sources;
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
#if WINDOWS
        Message = null;
#endif
        Phase = RecordingPhase.SelectingSources;
        await Setup.RefreshDevicesCommand.ExecuteAsync(null);
    }

    private bool CanNewRecording() => !Busy && Phase == RecordingPhase.Finished;

    [RelayCommand(CanExecute = nameof(CanNewRecording))]
    private void NewRecording()
    {
        if (!_startedByTeams)
        {
            Setup.Title = "";
            Setup.KeepAudio = false;
        }
        Setup.ShowsRecordingDetails = true;
        Message = null;
        Phase = RecordingPhase.Ready;
#if WINDOWS
        Notes = null;
        if (!_startedByTeams)
        {
            _manualWords = null;
            OnPropertyChanged(nameof(VocabularyLabel));
        }
#endif
    }

    private bool CanOpenFolder() => _canOpenFolder;

    [RelayCommand(CanExecute = nameof(CanOpenFolder))]
    private async Task OpenFolderAsync()
    {
        if (Folder is not null && !await _recordings.OpenFolderAsync(Folder))
            Message = "De opnamemap kon niet worden geopend.";
    }

    // Called after the close confirmation; transport remains disabled while writers close.
    public Task StopForCloseAsync() => CanStop() ? StopAsync() : Task.CompletedTask;

    private async Task StartIntervalAsync()
    {
        Busy = true;
        Message = null;
        try
        {
#if WINDOWS
            await Setup.Levels.StopAsync();
            Setup.Levels.Clear();
            Setup.DeviceMessage = null;
            if (Phase == RecordingPhase.Ready)
            {
                try
                {
                    if (_vocabularyProject is { } id &&
                        (await new NotebookStore(FileSystem.AppDataDirectory).ReadIndexAsync()).Project(id) != _manualWords)
                    {
                        Message = "Het project is gewijzigd. Kies het woordenboek opnieuw.";
                        return;
                    }
                    _sessionWords = await Models.Dictionary.ForRecordingAsync(_vocabularyProject);
                }
                catch (Exception ex) when (NotebookStore.IsStorageError(ex) || ex is ArgumentException)
                {
                    Message = ProjectVocabulary.ReadError;
                    return;
                }
            }
#endif
            if (Phase == RecordingPhase.Ready && Folder is { } folder)
            {
                // Preserve the model choice even if the app stops before capture can checkpoint its first tracks.
                Directory.CreateDirectory(folder);
                if (!await SaveSessionAsync())
                    return;
            }

            var interval = await _capture.StartAsync(_sources, Folder, _intervals.Count + 1, _sessionStart);
            _interval = interval;
            if (!await interval.Started)
            {
                var result = await FinishIntervalAsync(interval, stop: false);
                _capture.EndSession();
                var problem = result.Error ?? "Starten mislukt. Controleer de audiobronnen en probeer opnieuw.";
#if WINDOWS
                // A failed automatic start has no source picker. Surface that error to
                // the Teams monitor instead of attaching it to the manual devices.
                if (IsSelectingSources || (IsPreparingNew && !_startedByTeams))
                    Setup.DeviceMessage = problem;
                else
#endif
                    Message = problem;
                await SaveSessionAsync();
                return;
            }

            MicrophoneName = _sources.FirstOrDefault(source => !source.IsSystemAudio)?.Device.Name;
            OutputName = _sources.FirstOrDefault(source => source.IsSystemAudio)?.Device.Name;
#if WINDOWS
            if (Phase == RecordingPhase.Ready)
                Notes = new SessionNotesViewModel(Folder!, _createdAt, title: SessionTitle!);
#endif
            Phase = RecordingPhase.Capturing;
            await SaveSessionAsync();
            _timer ??= CreateTimer();
            _timer.Start();
        }
        catch (InvalidOperationException ex)
        {
            Message = ex.Message;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Message = "De opname kon niet worden opgeslagen. Controleer de toegang tot de opnamemap.";
        }
        finally
        {
            Busy = false;
        }
    }

    partial void OnPhaseChanged(RecordingPhase value) => UpdateModelLock();

    partial void OnBusyChanged(bool value) => UpdateModelLock();

    private void UpdateModelLock() => Model.SelectionLocked = Busy || HasOpenRecording;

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

        if (!_transcribing.IsCompleted && Stopwatch.GetElapsedTime(_lastCheck) >= TimeSpan.FromSeconds(8))
            TranscriptStatus = "Transcriptie loopt achter.";
        if (_transcribing.IsCompleted && Stopwatch.GetElapsedTime(_lastCheck) >= TimeSpan.FromSeconds(1))
        {
            _lastCheck = Stopwatch.GetTimestamp();
            _transcribing = TranscribeAsync(interval);
        }
        for (var index = 0; index < _sources.Length; index++)
        {
            if (_sources[index].IsSystemAudio)
                OutputLevel = interval.GetLevel(index);
            else
                MicrophoneLevel = interval.GetLevel(index);
        }
        Duration = TotalDuration() + interval.Elapsed;
    }

    private async Task EndIntervalAsync(RecordingPhase next)
    {
        Busy = true;
        _timer?.Stop();
        MicrophoneLevel = OutputLevel = 0;
        try
        {
#if WINDOWS
            if (IsSelectingSources)
                await Setup.StopDeviceWorkAsync();
#endif
            if (_interval is { } interval)
            {
                var result = await FinishIntervalAsync(interval, stop: true);
                Message = result.Error;
            }
            Duration = TotalDuration();
            Phase = next;
            if (next == RecordingPhase.Finished)
                _capture.EndSession();
#if WINDOWS
            if (Notes is { } notes)
                await notes.FlushAsync();
#endif
            var manifestSaved = await SaveSessionAsync();
            if (next == RecordingPhase.Finished && Folder is not null)
            {
                TranscriptStatus = "Transcript afronden…";
                await _transcribing;
                TranscriptStatus = "Transcript afronden…";
                if (await TranscribeAsync())
                {
                    try
                    {
                        var final = TranscriptSpeakers.Order(_segments);
                        var document = new TranscriptDocument(SessionTitle!, _language!, Guid.NewGuid(), final)
                            { SpeechModelId = _sessionModel!.Id };
                        if (final.Length > 0)
                        {
                            await _recordings.SaveTranscriptAsync(Folder, document);
                            TranscriptStatus = "Transcript opgeslagen in Sessies.";
                        }
                        if (_labelSpeakers)
                        {
                            using var cancellation = _speakerCancellation = new CancellationTokenSource();
                            AnalyzingSpeakers = true;
                            TranscriptStatus = OperatingSystem.IsWindows()
                                ? "Sprekers en tekst controleren…" : "Sprekers onderscheiden…";
                            try
                            {
                                final = await _analysis.LabelAsync(final, CompletedTracks(), _sessionModel!, _language!,
                                    cancellation.Token, _sessionWords);
                                cancellation.Token.ThrowIfCancellationRequested();
                                var reviewed = document with { Revision = Guid.NewGuid(), Segments = final };
                                if (final.Length > 0)
                                    await _recordings.SaveTranscriptAsync(Folder, reviewed);
                                document = reviewed;
                                TranscriptStatus = final.Any(segment => segment.Overlap || segment.ReplacementSuggestion is not null)
                                    ? "Transcript opgeslagen met gemarkeerde passages."
                                    : "Transcript opgeslagen in Sessies.";
                            }
                            catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
                            {
                                final = document.Segments;
                                TranscriptStatus = "Controle overgeslagen. Het eerste transcript is bewaard.";
                            }
                            catch (Exception ex) when (TranscriptAnalysis.IsUnavailable(ex))
                            {
                                final = document.Segments;
                                TranscriptStatus = "Controle mislukt. Het eerste transcript is bewaard. Controleer de sprekermodellen.";
                            }
                            finally
                            {
                                _speakerCancellation = null;
                                AnalyzingSpeakers = false;
                            }
                        }
                        if (final.Length == 0)
                        {
                            TranscriptStatus = "Geen tekst herkend. Audio blijft beschikbaar. Probeer opnieuw via Sessies of verwijder de audio.";
                            return;
                        }
#if WINDOWS
                        // Keep a complete transcript on disk even when the optional model fails or is cancelled.
                        if (_correctGrammar)
                            final = await CorrectGrammarAsync(document with { Segments = final });
#endif
                        TranscriptSaved = true;
                        _segments.ApplyFinal(final);
#if ANDROID
                        if (_transfer.Automatic && manifestSaved)
                            await _transfer.QueueAsync(Folder, document.Revision, audio: false, automatic: true);
#endif
                        if (final.Any(s => s.CheckLanguage))
                            TranscriptStatus += " Controleer de gemarkeerde Engelse passages.";
                        if (!_keepAudio && manifestSaved && _intervals.All(interval => interval.Error is null))
                            _recordings.RemoveTemporaryAudio(Folder);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        TranscriptStatus = "Opslaan of opruimen mislukt. Controleer de bestanden in de opnamemap.";
                    }
                }
            }
        }
        finally
        {
            Busy = false;
        }
    }

    private async Task<CaptureResult> FinishIntervalAsync(ICaptureInterval interval, bool stop)
    {
        try
        {
            var result = await (stop ? interval.StopAsync() : interval.Completion);
            _intervals.Add(result);
            return result;
        }
        finally
        {
            interval.Dispose();
            _interval = null;
        }
    }

    private TimeSpan TotalDuration() => new(_intervals.Sum(interval => interval.Duration.Ticks));

    private List<TranscriptTrack> CompletedTracks() => _intervals.SelectMany(interval => interval.Tracks
        .Where(track => track.File is not null)
        .Select(track => new TranscriptTrack(Path.Combine(Folder!, track.File!), track.Source, interval.Offset, true)))
        .ToList();

    private async Task<bool> TranscribeAsync(ICaptureInterval? active = null)
    {
        var folder = Folder!;
        var tracks = CompletedTracks();
        if (active is not null)
        {
            var number = _intervals.Count + 1;
            foreach (var source in _sources)
            {
                tracks.Add(new TranscriptTrack(Path.Combine(folder, source.TrackFile(number)),
                    source.Label, active.Offset, false));
            }
        }

        var additions = new List<TranscriptSegment>();
        try
        {
            await _transcription.ReadAvailableAsync(_sessionModel!, _language!, tracks, _positions, additions.Add,
                conversation: OperatingSystem.IsWindows() && _labelSpeakers, words: _sessionWords);
            if (active is not null)
                TranscriptStatus = null;
            return true;
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException
            or DllNotFoundException or EntryPointNotFoundException or TypeInitializationException
            or BadImageFormatException or OutOfMemoryException or ArgumentException or FormatException or InvalidDataException)
        {
            TranscriptStatus = "Transcriptie onderbroken. Audio blijft beschikbaar voor herstel.";
            return false;
        }
        finally
        {
            _segments.AddRange(additions);
        }
    }

    private async Task<bool> SaveSessionAsync()
    {
        if (Folder is null || !Directory.Exists(Folder))
            return false;

        try
        {
            var intervals = _intervals.ToArray();
            if (_interval is { } active)
            {
                var tracks = _sources.Select(source => new CapturedTrack(source.Label, source.Device.Name,
                    source.TrackFile(intervals.Length + 1), 0, 0)).ToArray();
                intervals = [.. intervals, new CaptureResult(active.Offset, active.Elapsed, tracks, null)];
            }
            var manifest = new RecordingManifest(SessionTitle!, _language!, _createdAt,
                Phase == RecordingPhase.Finished, intervals, _keepAudio, _sessionModel!.Id)
                { VocabularyProjectId = _vocabularyProject };
            await _recordings.SaveAsync(Folder, manifest);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            const string text = "De opnamegegevens konden niet worden opgeslagen. Controleer de bestanden in de opnamemap.";
            Message = Message is null ? text : $"{Message} {text}";
            return false;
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
