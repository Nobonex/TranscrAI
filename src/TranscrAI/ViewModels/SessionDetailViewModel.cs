using System.Collections.ObjectModel;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TranscrAI.Services;
#if ANDROID
using Android.Media;
#else
using Windows.Media.Core;
using Windows.Media.Playback;
#endif

namespace TranscrAI.ViewModels;

public sealed class EditablePassage(TranscriptSegment segment)
{
    public TimeSpan Offset { get; } = segment.Offset;
    public string Source { get; } = segment.Source;
    public string Label => $"{Offset:hh\\:mm\\:ss} / {Source}";
    public string Text { get; set; } = segment.Text;
}

public partial class SessionDetailViewModel(LocalRecordings recordings, LocalTranscription speech,
    DocumentViewModel documents) : ObservableObject
{
    private LocalRecording? _session;
    private RecordingManifest? _manifest;
    private TranscriptDocument? _saved;
    private MediaPlayer? _player;
    private IDispatcherTimer? _timer;
    private bool _readingPosition;

    public ObservableCollection<EditablePassage> Passages { get; } = [];
    public string[] Languages { get; } = ["Nederlands", "Engels"];
    public DocumentViewModel Documents { get; } = documents;
    public bool HasTranscript => _saved is not null;
    public bool ShowsRecoveryLanguage => _manifest is null && CanRecover;
    public bool CanRecover => !Busy && HasAudio && (!HasTranscript || HasInterruptions);
    public bool HasAudio => AudioFiles is { Length: > 0 };
    public bool ShowsTranscript => !ShowsDocuments;
    public string Breadcrumb => $"Sessies / {Title ?? "Opname"} / {(ShowsDocuments ? "Documenten" : "Transcript")}";
    private bool HasInterruptions => _manifest is null || !_manifest.Finished ||
        _manifest.Intervals.Any(interval => interval.Error is not null);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Breadcrumb))]
    public partial string? Title { get; set; }

    [ObservableProperty]
    public partial string? Status { get; private set; }

    [ObservableProperty]
    public partial string? AudioStatus { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsTranscript), nameof(Breadcrumb))]
    public partial bool ShowsDocuments { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRecover), nameof(ShowsRecoveryLanguage))]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand), nameof(RecoverCommand), nameof(OpenDocumentsCommand))]
    public partial bool Busy { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAudio), nameof(CanRecover), nameof(ShowsRecoveryLanguage))]
    [NotifyCanExecuteChangedFor(nameof(RecoverCommand))]
    public partial string[]? AudioFiles { get; private set; }

    [ObservableProperty]
    public partial string? AudioFile { get; set; }

    [ObservableProperty]
    public partial int RecoveryLanguageIndex { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PlaybackMaximum))]
    public partial double PlaybackDuration { get; private set; }

    public double PlaybackMaximum => Math.Max(1, PlaybackDuration);

    [ObservableProperty]
    public partial double PlaybackPosition { get; set; }

    public async Task LoadAsync(LocalRecording session)
    {
        ClosePlayback();
        _session = session;
        Status = null;
        ShowsDocuments = false;
        try { _manifest = await recordings.LoadManifestAsync(session.Folder); }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { _manifest = null; }
        if (_manifest?.Intervals is null || _manifest.Intervals.Any(interval => interval?.Tracks is null))
            _manifest = null;
        RecoveryLanguageIndex = _manifest?.Language == "en" ? 1 : 0;
        try { _saved = await recordings.LoadTranscriptAsync(session.Folder); }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { _saved = null; }
        if (_saved?.Segments is null || _saved.Segments.Any(segment => segment?.Text is null))
            _saved = null;
        Title = _saved?.Title ?? session.Title;
        Passages.Clear();
        foreach (var segment in _saved?.Segments ?? [])
            Passages.Add(new EditablePassage(segment));
        LoadAudioFiles();
        NotifyTranscript();
        if (HasInterruptions && (_manifest is not null || HasAudio))
            Status = "De opname bevat een onderbreking. Controleer het transcript en de beschikbare audio.";
    }

    private void LoadAudioFiles()
    {
        try
        {
            var files = new DirectoryInfo(_session!.Folder).EnumerateFiles("*.wav").OrderBy(file => file.Name).ToArray();
            AudioFiles = files.Select(file => file.Name).ToArray();
            AudioFile = AudioFiles.FirstOrDefault();
            AudioStatus = files.Length == 0 ? (HasTranscript ? "Geen lokale audio om terug te luisteren." : null) :
                $"{(_manifest?.KeepAudio == true ? "Audio bewaard" : "Audio beschikbaar voor herstel")} · {files.Sum(file => file.Length) / 1_000_000d:0.0} MB";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AudioFiles = [];
            Status = "De opnamemap is niet toegankelijk.";
        }
    }

    private bool CanSave() => !Busy && HasTranscript;

    [RelayCommand]
    private void AddPassage()
    {
        if (HasTranscript && !Busy)
            Passages.Add(new EditablePassage(new TranscriptSegment(Passages.LastOrDefault()?.Offset ?? TimeSpan.Zero,
                "Correctie", "")));
    }

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task SaveAsync()
    {
        Busy = true;
        try
        {
            var title = string.IsNullOrWhiteSpace(Title) ? _session!.Title : Title.Trim();
            var text = Passages.Where(passage => !string.IsNullOrWhiteSpace(passage.Text))
                .Select(passage => new TranscriptSegment(passage.Offset, passage.Source, passage.Text.Trim())).ToArray();
            if (title != _saved!.Title || !_saved.Segments.SequenceEqual(text))
            {
                var document = new TranscriptDocument(title, _saved.Language, Guid.NewGuid(), text);
                await recordings.SaveTranscriptAsync(_session!.Folder, document);
                _saved = document;
            }
            if (_manifest is not null && _manifest.Title != title)
            {
                var updated = _manifest with { Title = title };
                await recordings.SaveAsync(_session!.Folder, updated);
                _manifest = updated;
            }
            Status = "Transcript opgeslagen.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status = "Opslaan mislukt. Je bewerkingen blijven beschikbaar.";
        }
        finally { Busy = false; }
    }

    [RelayCommand(CanExecute = nameof(CanRecover))]
    private async Task RecoverAsync(CancellationToken token)
    {
        Busy = true;
        try
        {
            if (HasTranscript && !await Application.Current!.Windows.First().Page!.DisplayAlertAsync(
                    "Transcript vervangen?", "Geslaagd herstel vervangt het huidige transcript en handmatige correcties.",
                    "Transcript herstellen", "Annuleren"))
                return;
            ClosePlayback();
            var option = SpeechModelCatalog.Find(_manifest?.SpeechModelId)
                ?? throw new InvalidOperationException("Het transcriptiemodel van deze opname is niet beschikbaar.");
            Status = $"{option.Name} controleren…";
            if (!await speech.PrepareAsync(option, cancellationToken: token))
                throw new InvalidOperationException($"Download {option.Name} via Instellingen om deze opname te herstellen.");
            Status = $"Opgeslagen audio transcriberen met {option.Name}…";
            var folder = _session!.Folder;
            var savedTracks = _manifest?.Intervals.SelectMany(interval => interval.Tracks
                .Where(track => track.File is not null && Path.GetFileName(track.File) == track.File && File.Exists(Path.Combine(folder, track.File)))
                .Select(track => new TranscriptTrack(Path.Combine(folder, track.File!), track.Source, interval.Offset, true)))
                .ToArray() ?? [];
            var known = savedTracks.Select(track => track.File).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var tracks = savedTracks.Concat((AudioFiles ?? []).Where(file => !known.Contains(Path.Combine(folder, file)))
                .Select(file => new TranscriptTrack(Path.Combine(folder, file),
                     file.Contains("systeemgeluid", StringComparison.OrdinalIgnoreCase) ? RecordingSource.OutputLabel : "Microfoon",
                    TimeSpan.Zero, true))).ToArray();
            var segments = new List<TranscriptSegment>();
            var language = _manifest?.Language ?? (RecoveryLanguageIndex == 1 ? "en" : "nl");
            await speech.ReadAvailableAsync(option, language, tracks, [], segments.Add, token);
            var transcript = new TranscriptDocument(Title ?? _session.Title, language,
                Guid.NewGuid(), segments.OrderBy(segment => segment.Offset).ToArray());
            await recordings.SaveTranscriptAsync(folder, transcript);
            _saved = transcript;
            Passages.Clear();
            foreach (var segment in transcript.Segments)
                Passages.Add(new EditablePassage(segment));
            NotifyTranscript();
            Status = savedTracks.Length != tracks.Length
                ? "Hersteld transcript opgeslagen. Tijdmarkeringen van fragmenten zonder metadata zijn relatief."
                : "Hersteld transcript opgeslagen.";
            if (_manifest is { KeepAudio: false } && tracks.Length > 0)
            {
                recordings.RemoveTemporaryAudio(folder);
                LoadAudioFiles();
            }
        }
        catch (OperationCanceledException) { Status = "Herstel geannuleerd. De audio is bewaard."; }
        catch (Exception ex) when (ex is InvalidOperationException or PlatformNotSupportedException)
        { Status = ex.Message; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DllNotFoundException or
            EntryPointNotFoundException or TypeInitializationException or BadImageFormatException or OutOfMemoryException
            or ArgumentException or FormatException or InvalidDataException)
        { Status = "Herstel mislukt. De originele fragmenten blijven beschikbaar."; }
        finally { Busy = false; }
    }

    private void NotifyTranscript()
    {
        OnPropertyChanged(nameof(HasTranscript));
        OnPropertyChanged(nameof(CanRecover));
        OnPropertyChanged(nameof(ShowsRecoveryLanguage));
        SaveCommand.NotifyCanExecuteChanged();
        RecoverCommand.NotifyCanExecuteChanged();
        OpenDocumentsCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    private void CancelRecovery() => RecoverCommand.Cancel();

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task OpenDocumentsAsync()
    {
        if (OperatingSystem.IsAndroid() && ShowsDocuments)
            return;

        await SaveAsync();
        if (Status?.StartsWith("Opslaan mislukt", StringComparison.Ordinal) == true)
            return;
        ClosePlayback();
        await Documents.LoadAsync(_session!.Folder, _saved!);
        ShowsDocuments = true;
    }

    [RelayCommand]
    private void OpenTranscript() => ShowsDocuments = false;

    [RelayCommand]
    private void PlayAudio()
    {
        if (AudioFile is null || _session is null)
            return;
        if (_player is null)
        {
#if ANDROID
            var player = new MediaPlayer();
            try
            {
                player.SetDataSource(Path.Combine(_session.Folder, AudioFile));
                player.Prepare();
                _player = player;
            }
            catch (Exception ex) when (ex is Java.Lang.Exception or IOException)
            {
                player.Release();
                player.Dispose();
                Status = "Dit audiofragment kon niet worden afgespeeld.";
                return;
            }
            player.Error += (_, args) =>
            {
                args.Handled = true;
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    if (_player != player)
                        return;
                    ClosePlayback();
                    Status = "Dit audiofragment kon niet worden afgespeeld.";
                });
            };
#else
            _player = new MediaPlayer
            {
                Source = MediaSource.CreateFromUri(new Uri(Path.Combine(_session.Folder, AudioFile)))
            };
            _player.MediaFailed += (_, _) => MainThread.BeginInvokeOnMainThread(() =>
            {
                ClosePlayback();
                Status = "Dit audiofragment kon niet worden afgespeeld.";
            });
#endif
        }
#if ANDROID
        _player.Start();
#else
        _player.Play();
#endif
        _timer ??= CreateTimer();
        _timer.Start();
    }

    [RelayCommand]
    private void PauseAudio() => _player?.Pause();

    partial void OnAudioFileChanged(string? value) => ClosePlayback();

    partial void OnPlaybackPositionChanged(double value)
    {
#if ANDROID
        if (!_readingPosition && _player is not null)
            _player.SeekTo((int)(value * 1000));
#else
        if (!_readingPosition && _player?.PlaybackSession.CanSeek == true)
            _player.PlaybackSession.Position = TimeSpan.FromSeconds(value);
#endif
    }

    private IDispatcherTimer CreateTimer()
    {
        var timer = Application.Current!.Dispatcher.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(250);
        timer.Tick += (_, _) =>
        {
#if ANDROID
            if (_player is not { } playback)
                return;
            _readingPosition = true;
            PlaybackDuration = playback.Duration / 1000d;
            PlaybackPosition = playback.CurrentPosition / 1000d;
#else
            if (_player?.PlaybackSession is not { } playback)
                return;
            _readingPosition = true;
            PlaybackDuration = playback.NaturalDuration.TotalSeconds;
            PlaybackPosition = playback.Position.TotalSeconds;
#endif
            _readingPosition = false;
        };
        return timer;
    }

    public void ClosePlayback()
    {
        _timer?.Stop();
#if ANDROID
        _player?.Release();
#endif
        _player?.Dispose();
        _player = null;
        PlaybackPosition = 0;
        PlaybackDuration = 0;
    }

    [RelayCommand]
    private async Task DeleteAudioAsync()
    {
        if (_session is null || Busy || !HasAudio)
            return;
        var page = Application.Current!.Windows.First().Page!;
        if (!await page.DisplayAlertAsync("Audio verwijderen?", "Terugluisteren en opnieuw transcriberen zijn daarna niet mogelijk.",
                "Audio verwijderen", "Annuleren"))
            return;
        ClosePlayback();
        try
        {
            recordings.RemoveTemporaryAudio(_session.Folder);
            LoadAudioFiles();
            Status = "Audio verwijderd.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { Status = "Audio kon niet volledig worden verwijderd."; }
    }

    public async Task<bool> DeleteAsync()
    {
        if (_session is null || Busy || Documents.Busy)
            return false;
        var page = Application.Current!.Windows.First().Page!;
        if (!await page.DisplayAlertAsync("Sessie verwijderen?",
                "De lokale audio, het transcript en de concepten worden verwijderd. Geëxporteerde bestanden buiten de sessiemap blijven staan.",
                "Verwijderen", "Annuleren"))
            return false;
        ClosePlayback();
        try { recordings.DeleteSession(_session.Folder); return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status = "De sessie kon niet volledig worden verwijderd.";
            return false;
        }
    }
}
