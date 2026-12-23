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

public sealed partial class EditablePassage(TranscriptSegment segment, Action changed) : ObservableObject
{
    public TimeSpan Offset => segment.Offset;
    public string Source => segment.Source;
    public string Label => (segment with { ReplacementSuggestion = ReplacesPassage ? Suggestion : null }).Label;
    [ObservableProperty]
    public partial bool IsMatch { get; internal set; }

    public string Text
    {
        get;
        set
        {
            if (value == field)
                return;
            field = value;
            OnPropertyChanged();
            changed();
        }
    } = segment.Text;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSuggestion), nameof(Label))]
    public partial string? Suggestion { get; private set; } = segment.ReplacementSuggestion ?? segment.OverlapSuggestion;

    public bool HasSuggestion => !string.IsNullOrWhiteSpace(Suggestion);
    private bool ReplacesPassage => segment.ReplacementSuggestion is not null;
    public string SuggestionHeading => ReplacesPassage ? "Alternatieve transcriptie" : "Mogelijke tweede stem";
    public string SuggestionAction => ReplacesPassage ? "Vervangen" : "Toevoegen";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOriginal))]
    public partial string? OriginalText { get; private set; } = segment.OriginalText;
    public bool HasOriginal => OriginalText is not null;

    internal void ApplyCorrection(string value)
    {
        if (Text == value)
            return;
        OriginalText = value == OriginalText ? null : OriginalText ?? Text;
        Text = value;
    }

    [RelayCommand]
    private async Task RestoreAsync()
    {
        if (OriginalText is { } original && await Application.Current!.Windows.First().Page!.DisplayAlertAsync(
                "Oorspronkelijke passage herstellen?", original, "Herstellen", "Annuleren"))
        {
            OriginalText = null;
            Text = original;
            changed();
        }
    }

    [RelayCommand]
    private void AddSuggestion()
    {
        if (!HasSuggestion)
            return;
        if (ReplacesPassage)
            ApplyCorrection(Suggestion!);
        else
            Text = $"{Text.TrimEnd()}\n{Suggestion}".Trim();
        DismissSuggestion();
    }

    [RelayCommand]
    private void DismissSuggestion()
    {
        Suggestion = null;
        changed();
    }

    internal TranscriptSegment ToSegment() => segment with
    {
        Text = Text.Trim(),
        OriginalText = OriginalText == Text.Trim() ? null : OriginalText,
        OverlapSuggestion = ReplacesPassage ? null : Suggestion,
        ReplacementSuggestion = ReplacesPassage ? Suggestion : null,
        CheckLanguage = segment.CheckLanguage && DutchTranscript.LooksEnglish(Text)
    };
}

public partial class SessionDetailViewModel(LocalRecordings recordings, LocalTranscription speech,
    DocumentViewModel documents, TranscriptAnalysis analysis,
#if WINDOWS
    PersonalDictionary vocabulary,
    ModelsViewModel models,
#elif ANDROID
    PhoneTransferViewModel transfer,
#endif
    IPreferences preferences) : ObservableObject
{
    private LocalRecording? _session;
    private RecordingManifest? _manifest;
    private TranscriptDocument? _saved;
    private MediaPlayer? _player;
    private IDispatcherTimer? _timer;
    private bool _readingPosition;

    public ObservableCollection<EditablePassage> Passages { get; } = [];
    private EditablePassage? _match;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSearchText))]
    public partial string? SearchText { get; set; }

    public bool HasSearchText => !string.IsNullOrWhiteSpace(SearchText);

    [ObservableProperty]
    public partial string? SearchStatus { get; private set; }

    partial void OnSearchTextChanged(string? value)
    {
        if (_match is not null)
            _match.IsMatch = false;
        _match = null;
        SearchStatus = null;
    }

    internal EditablePassage? FindNext()
    {
        if (!HasSearchText)
            return null;
        var term = SearchText!.Trim();
        var hits = Passages.Where(item =>
            item.Text?.Contains(term, StringComparison.CurrentCultureIgnoreCase) == true ||
            item.Label.Contains(term, StringComparison.CurrentCultureIgnoreCase)).ToArray();
        if (_match is not null)
            _match.IsMatch = false;
        if (hits.Length == 0)
        {
            SearchStatus = "Geen passage gevonden.";
            _match = null;
            return null;
        }
        var index = (Array.IndexOf(hits, _match) + 1) % hits.Length;
        _match = hits[index];
        _match.IsMatch = true;
        SearchStatus = $"Passage {index + 1} van {hits.Length} · {_match.Label}";
        return _match;
    }

    public string[] Languages { get; } = SpeechModelCatalog.RecoveryOptions.Select(item =>
        $"{item.Model.Name} · {item.Language switch { "en" => "Engels", "auto" => "Automatisch", _ => "Nederlands" }}").ToArray();
    public DocumentViewModel Documents { get; } = documents;
    public bool HasTranscript => _saved is not null;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTransferStatus))]
    public partial string? TransferStatus { get; private set; }
    public bool HasTransferStatus => !string.IsNullOrEmpty(TransferStatus);

#if ANDROID
    internal void RefreshTransfer() => TransferStatus = !HasEdits && _saved is { } document
        ? transfer.ProgressFor(document.Revision) : null;
#endif
#if WINDOWS
    public DictionaryViewModel Dictionary { get; } = new(vocabulary);

    private Task<NotebookProject?> VocabularyProjectAsync() =>
        ProjectVocabulary.ForSessionAsync(_session!.Folder, _manifest?.VocabularyProjectId);

    internal async Task<DictionaryViewModel?> SessionDictionaryAsync()
    {
        // Adding a word from a transcript always targets that recording. The
        // dictionary screen may still be showing an unrelated project.
        var target = new DictionaryViewModel(vocabulary);
        try
        {
            await target.SelectAsync(await VocabularyProjectAsync());
            if (!target.HasError)
                return target;
        }
        catch (Exception ex) when (NotebookStore.IsStorageError(ex)) { }
        Status = ProjectVocabulary.ReadError;
        return null;
    }

    private async Task<Vocabulary> SessionWordsAsync() =>
        await vocabulary.ForRecordingAsync((await VocabularyProjectAsync())?.Id);

    internal void WordSaved() => Status = "Woord opgeslagen in het woordenboek.";

    internal async Task<TranscriptDocument?> PrepareChatAsync()
    {
        if (Busy || ShowsDocuments || !HasTranscript || !await FlushNotesAsync() || (HasEdits && !await TrySaveAsync()))
            return null;
        Notes?.SelectPage(NotebookPage.Transcript);
        ClosePlayback();
        return _saved;
    }

    internal EditablePassage? LocateSource(int number)
    {
        SearchText = null;
        if (_match is not null)
            _match.IsMatch = false;
        // Saving drops empty edits; source numbers refer to the saved order.
        _match = Passages.Where(p => !string.IsNullOrWhiteSpace(p.Text)).ElementAtOrDefault(number - 1);
        if (_match is not null)
            _match.IsMatch = true;
        return _match;
    }
#endif
    public bool RequiresLeaveCheck => Busy || HasEdits || (ShowsDocuments && (Documents.Editing || Documents.Busy))
#if WINDOWS
        || Notes?.IsDirty == true || Notes?.ReadEditorAsync is not null
#endif
        ;
    public bool ShowsRecoveryLanguage => !Busy && HasAudio;
    public bool CanRecover => CanEdit && HasAudio;
    public bool HasAudio => AudioFiles is { Length: > 0 };
    public bool ShowsAudioExport => OperatingSystem.IsAndroid() && HasAudio;
    public bool ShowsTranscript => !ShowsDocuments;
#if ANDROID
    public bool CanUseAudio => true;
    public string Breadcrumb => $"Sessies / {Title ?? "Opname"} / {(ShowsDocuments ? "Documenten" : "Transcript")}";
#endif
    private bool HasInterruptions => _manifest is null || !_manifest.Finished ||
        _manifest.Intervals.Any(interval => interval.Error is not null);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Breadcrumb))]
    public partial string? Title { get; set; }

    internal bool HasEdits { get; private set; }

    partial void OnTitleChanged(string? value) => MarkEdited();

    private void MarkEdited()
    {
        if (HasTranscript && !Busy && !HasEdits)
        {
            HasEdits = true;
            TransferStatus = null;
            Status = "Gewijzigd · wordt bewaard bij het verlaten van het transcript.";
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatus))]
    public partial string? Status { get; private set; }
    public bool HasStatus => !string.IsNullOrWhiteSpace(Status);

    [ObservableProperty]
    public partial string? AudioStatus { get; private set; }

    [ObservableProperty]
    public partial bool AudioOptionsExpanded { get; private set; }

    [RelayCommand]
    private void ToggleAudioOptions()
    {
        if (!Busy && HasTranscript)
            AudioOptionsExpanded = !AudioOptionsExpanded;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsTranscript), nameof(Breadcrumb))]
    public partial bool ShowsDocuments { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRecover), nameof(ShowsRecoveryLanguage), nameof(CanEdit), nameof(TranscriptReadOnly))]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand), nameof(RecoverCommand), nameof(OpenDocumentsCommand), nameof(ToggleGrammarCommand))]
    [NotifyCanExecuteChangedFor(nameof(ExportAudioCommand))]
    public partial bool Busy { get; private set; }
    public bool TranscriptReadOnly => Busy || !CanUseAudio;
    public bool CanEdit => !TranscriptReadOnly;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAudio), nameof(CanRecover), nameof(ShowsRecoveryLanguage), nameof(ShowsAudioExport))]
    [NotifyCanExecuteChangedFor(nameof(RecoverCommand), nameof(ExportAudioCommand))]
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
        Busy = true;
        try
        {
#if WINDOWS
            if (session.IsNote)
            {
                var editor = new SessionNotesViewModel(session.Folder, session.CreatedAt, standalone: true, title: session.Title);
                await editor.LoadAsync();
                OpenNote(session, editor);
                return;
            }
#endif
            await ReadSessionAsync(session);
#if WINDOWS
            var notes = new SessionNotesViewModel(session.Folder, session.CreatedAt, title: Title ?? session.Title);
            await notes.LoadAsync();
            if (!HasTranscript && (!string.IsNullOrEmpty(notes.Text) || notes.Unreadable))
                notes.SelectPage(NotebookPage.Notes);
            Notes = notes;
#endif
        }
        finally { Busy = false; }
    }

    private async Task ReadSessionAsync(LocalRecording session)
    {
        ClosePlayback();
        _session = session;
        _saved = null;
        SearchText = null;
        Status = null;
        ShowsDocuments = false;
        try { _manifest = await recordings.LoadManifestAsync(session.Folder); }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { _manifest = null; }
        if (_manifest?.Intervals is null || _manifest.Intervals.Any(interval => interval?.Tracks is null))
            _manifest = null;
        try { _saved = await recordings.LoadTranscriptAsync(session.Folder); }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { _saved = null; }
        if (_saved?.Segments is null || _saved.Segments.Any(segment => segment?.Text is null))
            _saved = null;
        var language = _saved?.Language ?? _manifest?.Language;
        // Older transcripts only supported automatic recognition with Parakeet.
        var modelId = _saved?.SpeechModelId ?? (_saved?.Language == "auto" ? null : _manifest?.SpeechModelId);
        RecoveryLanguageIndex = SpeechModelCatalog.RecoveryIndex(modelId, language);
        Title = _saved?.Title ?? session.Title;
        Passages.Clear();
        foreach (var segment in _saved?.Segments ?? [])
            Passages.Add(new EditablePassage(segment, MarkEdited));
        HasEdits = false;
        AudioOptionsExpanded = !HasTranscript || HasInterruptions;
#if ANDROID
        RefreshTransfer();
#endif
        LoadAudioFiles();
        NotifyTranscript();
        if (HasInterruptions && (_manifest is not null || HasAudio))
            Status = "De opname bevat een onderbreking. Controleer het transcript en de beschikbare audio.";
        else if (Passages.Any(p => p.HasSuggestion))
            Status = "Er zijn voorstellen voor de gemarkeerde passages.";
        else if (_saved?.Segments.Any(s => s.CheckLanguage) == true)
            Status = "Mogelijk Engels herkend. Zoek op ‘controleer taal’ om de passages na te lopen.";
        else if (HasTranscript && Passages.Count == 0)
            Status = "Geen tekst herkend. Voeg een passage toe om zelf tekst in te voeren.";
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

    private bool CanSave() => CanEdit && HasTranscript;

    private CancellationTokenSource? GrammarCancellation { get; set; }
    public string GrammarAction => GrammarCancellation is null ? "Grammatica" : "Annuleren";
    private bool CanToggleGrammar() => OperatingSystem.IsWindows() && (CanSave() || GrammarCancellation is not null);

    // Keep focus on the same button. Moving it to WinUI's ItemsRepeater while the
    // editor is being made read-only can cancel a pending accessibility focus request.
    [RelayCommand(CanExecute = nameof(CanToggleGrammar), AllowConcurrentExecutions = true)]
    private async Task ToggleGrammarAsync()
    {
#if WINDOWS
        if (GrammarCancellation is not null)
        {
            GrammarCancellation.Cancel();
            return;
        }
        if (!CanSave() || _saved is null)
            return;
        var input = Passages.Select(p => p.ToSegment()).ToArray();
        if (!input.Any(p => !string.IsNullOrWhiteSpace(p.Text)))
        {
            Status = "Geen tekst om te controleren.";
            return;
        }
        using var cancellation = GrammarCancellation = new CancellationTokenSource();
        OnPropertyChanged(nameof(GrammarAction));
        Busy = true;
        try
        {
            var (result, message) = await models.CorrectAsync(input, _saved.Language, text => Status = text,
                cancellation.Token, await SessionWordsAsync());
            if (result is { Changed: > 0 })
            {
                for (var index = 0; index < result.Segments.Length; index++)
                    if (result.Segments[index].Text != input[index].Text)
                        Passages[index].ApplyCorrection(result.Segments[index].Text);
                HasEdits = true;
            }
            Status = message;
        }
        catch (Exception ex) when (NotebookStore.IsStorageError(ex) || ex is ArgumentException)
        {
            Status = ProjectVocabulary.ReadError;
        }
        finally
        {
            GrammarCancellation = null;
            OnPropertyChanged(nameof(GrammarAction));
            Busy = false;
        }
#else
        await Task.CompletedTask;
#endif
    }

    [RelayCommand]
    private void AddPassage()
    {
        if (HasTranscript && !Busy)
            Passages.Add(new EditablePassage(new TranscriptSegment(Passages.LastOrDefault()?.Offset ?? TimeSpan.Zero,
                "Correctie", ""), MarkEdited));
    }

    [RelayCommand(CanExecute = nameof(CanSave))]
    private Task SaveAsync() => TrySaveAsync();

    public async Task<bool> TryLeaveAsync()
    {
        if (Busy)
            return false;
#if WINDOWS
        if (!await FlushNotesAsync())
            return false;
#endif
        if (ShowsDocuments)
            return await Documents.ConfirmLeaveAsync();
        if (!HasEdits || await TrySaveAsync())
            return true;
        return await Application.Current!.Windows.First().Page!.DisplayAlertAsync(
            "Opslaan mislukt", "Je wijzigingen konden niet worden bewaard. Wil je het transcript toch verlaten?",
            "Wijzigingen verwerpen", "Terug naar transcript");
    }

    private async Task<bool> TrySaveAsync()
    {
        if (!CanSave())
            return false;
        Busy = true;
        try
        {
            var title = string.IsNullOrWhiteSpace(Title) ? _session!.Title : Title.Trim();
            var text = Passages.Where(passage => !string.IsNullOrWhiteSpace(passage.Text))
                .Select(passage => passage.ToSegment()).ToArray();
            if (title != _saved!.Title || !_saved.Segments.SequenceEqual(text))
            {
                var document = _saved with { Title = title, Revision = Guid.NewGuid(), Segments = text };
                await recordings.SaveTranscriptAsync(_session!.Folder, document);
                _saved = document;
            }
            if (_manifest is not null && _manifest.Title != title)
            {
                var updated = _manifest with { Title = title };
                await recordings.SaveAsync(_session!.Folder, updated);
                _manifest = updated;
            }
            Title = title;
#if WINDOWS
            if (HasEdits)
                SessionUpdated?.Invoke();
#endif
            HasEdits = false;
            Status = "Transcript opgeslagen.";
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status = "Opslaan mislukt. Je bewerkingen blijven beschikbaar.";
            return false;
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
            if ((uint)RecoveryLanguageIndex >= SpeechModelCatalog.RecoveryOptions.Length)
                throw new InvalidOperationException("Kies eerst een taal en model.");
            var (option, language) = SpeechModelCatalog.RecoveryOptions[RecoveryLanguageIndex];
            Status = $"{option.Name} controleren…";
            if (!await speech.PrepareAsync(option, cancellationToken: token))
                throw new InvalidOperationException($"Download {option.Name} via {(OperatingSystem.IsWindows() ? "Modellen" : "Instellingen")} om deze opname te herstellen.");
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
            if (HasTranscript && _manifest is not null &&
                savedTracks.Length < _manifest.Intervals.Sum(interval => interval.Tracks.Count(track => track.File is not null)))
                throw new InvalidOperationException("Audiofragmenten ontbreken. Het huidige transcript is behouden.");
            var speakers = preferences.Get(SpeakerSettingsViewModel.Key, false);
            Vocabulary? words = null;
#if WINDOWS
            try { words = await SessionWordsAsync(); }
            catch (Exception ex) when (NotebookStore.IsStorageError(ex) || ex is ArgumentException)
            {
                Status = ProjectVocabulary.ReadError;
                return;
            }
#endif
            await speech.ReadAvailableAsync(option, language, tracks, [], segments.Add, token,
                conversation: OperatingSystem.IsWindows() && speakers, words: words);
            var final = TranscriptSpeakers.Order(segments);
            if (speakers)
            {
                Status = OperatingSystem.IsWindows() ? "Sprekers en tekst controleren…" : "Sprekers onderscheiden…";
                final = await analysis.LabelAsync(final, tracks, option, language, token, words);
            }
            if (final.Length == 0)
                throw new InvalidOperationException("Geen tekst herkend. De audio en eventuele eerdere tekst zijn behouden.");
            token.ThrowIfCancellationRequested();
            var transcript = new TranscriptDocument(Title ?? _session.Title, language, Guid.NewGuid(), final)
                { SpeechModelId = option.Id };
            await recordings.SaveTranscriptAsync(folder, transcript);
            _saved = transcript;
            TransferStatus = null;
            SearchText = null;
            Passages.Clear();
            foreach (var segment in transcript.Segments)
                Passages.Add(new EditablePassage(segment, MarkEdited));
            HasEdits = false;
            NotifyTranscript();
#if WINDOWS
            SessionUpdated?.Invoke();
#endif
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
        ToggleGrammarCommand.NotifyCanExecuteChanged();
        RecoverCommand.NotifyCanExecuteChanged();
        OpenDocumentsCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    private void CancelRecovery() => RecoverCommand.Cancel();

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task OpenDocumentsAsync()
    {
        if (ShowsDocuments || !await TrySaveAsync())
            return;

        Busy = true;
        try
        {
            ClosePlayback();
            await Documents.LoadAsync(_session!.Folder, _saved!);
#if WINDOWS
            // The user can keep typing or change tabs while drafts are loading.
            if (!await FlushNotesAsync())
                return;
            Notes?.SelectPage(NotebookPage.Transcript);
#endif
            ShowsDocuments = true;
        }
        finally { Busy = false; }
    }

    [RelayCommand]
    private async Task OpenTranscriptAsync()
    {
        if (ShowsDocuments && await Documents.ConfirmLeaveAsync())
        {
            ShowsDocuments = false;
#if WINDOWS
            SessionUpdated?.Invoke();
#endif
        }
    }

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

    private bool CanExportAudio() => ShowsAudioExport && !Busy;

    [RelayCommand]
    private void CancelTransfer() => TransferCommand.Cancel();

    [RelayCommand]
    private async Task TransferAsync(CancellationToken token)
    {
#if ANDROID
        if (!CanSave() || _session is not { } session || (HasEdits && !await TrySaveAsync()))
            return;
        Busy = true;
        try
        {
            var page = Application.Current!.Windows.First().Page!;
            const string text = "Alleen transcript", withAudio = "Transcript en audio", file = "Sessie als bestand opslaan";
            var destination = transfer.Paired
                ? await page.DisplayActionSheetAsync("Naar pc", "Annuleren", null,
                    HasAudio ? new[] { text, withAudio, file } : new[] { text, file })
                : await page.DisplayActionSheetAsync("Naar pc", "Annuleren", null, "Pc koppelen", file);
            if (destination == "Pc koppelen")
            {
                await transfer.PairCommand.ExecuteAsync(null);
                if (!transfer.Paired)
                {
                    Status = transfer.Status;
                    return;
                }
                destination = await page.DisplayActionSheetAsync("Naar pc", "Annuleren", null,
                    HasAudio ? new[] { text, withAudio } : new[] { text });
            }
            if (destination == file)
            {
                var selection = HasAudio
                    ? await page.DisplayActionSheetAsync("Sessiebestand · onversleuteld", "Annuleren", null, text, withAudio)
                    : await page.DisplayAlertAsync("Sessiebestand opslaan?", "Het bestand bevat het onversleutelde transcript.",
                        "Opslaan", "Annuleren") ? text : null;
                if (selection is not (text or withAudio))
                    return;
                var name = FormattableString.Invariant($"TranscrAI-{session.CreatedAt:yyyyMMdd-HHmmss}.transcrai");
                var revision = _saved!.Revision;
                var saved = await AndroidAudioExport.SaveAsync(name, "application/octet-stream",
                    (stream, ct) => SessionPackage.WriteAsync(session.Folder, revision, selection == withAudio, stream, ct), token);
                if (saved is not null)
                    Status = $"Opgeslagen: {saved}";
                return;
            }
            if (destination is not (text or withAudio))
                return;
            token.ThrowIfCancellationRequested();
            await transfer.QueueAsync(session.Folder, _saved!.Revision, destination == withAudio);
        }
        catch (OperationCanceledException) { Status = "Overdracht geannuleerd."; }
        catch (InvalidOperationException ex) { Status = ex.Message; }
        catch (Exception) { Status = "Overdracht mislukt. Controleer de sessie en probeer opnieuw."; }
        finally { Busy = false; }
#else
        await Task.CompletedTask;
#endif
    }

    [RelayCommand]
    private void CancelAudioExport() => ExportAudioCommand.Cancel();

    [RelayCommand(CanExecute = nameof(CanExportAudio))]
    private async Task ExportAudioAsync(CancellationToken token)
    {
#if ANDROID
        if (!CanExportAudio() || _session is not { } session || AudioFiles is not { Length: > 0 } files)
            return;

        Busy = true;
        var previousStatus = Status;
        try
        {
            if (files.Length > 1)
            {
                var selected = AudioFile ?? files[0];
                var all = $"Alle {files.Length} fragmenten (ZIP)";
                var single = $"Alleen {selected}";
                var choice = await Application.Current!.Windows.First().Page!.DisplayActionSheetAsync(
                    "Audio exporteren", "Annuleren", null, all, single);
                if (choice == single)
                    files = [selected];
                else if (choice != all)
                    return;
            }

            var export = new AudioExport(session.Folder, _manifest?.CreatedAt ?? session.CreatedAt, files);
            Status = "Audio exporteren…";
            var name = await AndroidAudioExport.SaveAsync(export, token);
            Status = name is null ? previousStatus : $"Audio geëxporteerd: {name}";
        }
        catch (OperationCanceledException) { Status = "Export geannuleerd."; }
        catch (InvalidOperationException ex) { Status = ex.Message; }
        catch (InvalidDataException) { Status = "Audiofragment niet beschikbaar. Open de opname opnieuw."; }
        catch (Exception ex) when (ex is Java.Lang.Exception or IOException or UnauthorizedAccessException or
            ArgumentException or NotSupportedException)
        { Status = "Export mislukt. Controleer de vrije ruimte of kies een andere map."; }
        finally { Busy = false; }
#else
        await Task.CompletedTask;
#endif
    }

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
        var message = "Terugluisteren en opnieuw transcriberen zijn daarna niet mogelijk.";
#if ANDROID
        if (transfer.Pending)
            message += " Wachtende overdrachten met deze audio vervallen.";
#endif
        if (!await page.DisplayAlertAsync("Audio verwijderen?", message, "Audio verwijderen", "Annuleren"))
            return;
        ClosePlayback();
        try
        {
#if ANDROID
            await transfer.ForgetAsync(_session.Folder, audioOnly: true);
#endif
            recordings.RemoveTemporaryAudio(_session.Folder);
            LoadAudioFiles();
            Status = "Audio verwijderd.";
#if WINDOWS
            if (!HasTranscript && !HasAudio && Notes is { } notes &&
                !File.Exists(Path.Combine(_session.Folder, "transcript.json")))
            {
                notes.DetachRecording();
                OpenNote(notes.Snapshot.AsRecording(notes.Folder), notes);
            }
            SessionUpdated?.Invoke();
#endif
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        { Status = "Audio kon niet volledig worden verwijderd."; }
    }

    public async Task<bool> DeleteAsync()
    {
        if (_session is null || Busy || Documents.Busy)
            return false;
        var page = Application.Current!.Windows.First().Page!;
        var title = "Sessie verwijderen?";
        var message = "De lokale audio, het transcript en de concepten worden verwijderd. Geëxporteerde bestanden buiten de sessiemap blijven staan.";
#if WINDOWS
        if (_session.IsNote)
        {
            title = "Notitie verwijderen?";
            message = "De notitie wordt definitief verwijderd. Subpagina’s blijven bij Losse notities.";
        }
        else
            message = "De lokale audio, het transcript, je notities en de concepten worden verwijderd. Subpagina’s en geëxporteerde bestanden buiten de sessiemap blijven staan.";
#elif ANDROID
        if (transfer.Pending)
            message += " Wachtende overdrachten van deze sessie vervallen.";
#endif
        if (!await page.DisplayAlertAsync(title, message, "Verwijderen", "Annuleren"))
            return false;
        ClosePlayback();
#if WINDOWS
        if (!await FlushNotesAsync())
            return false;
        if (_session.IsNote && !Directory.Exists(_session.Folder))
            return true;
#endif
        try
        {
#if WINDOWS
            var store = NotebookStore.ForFolder(_session.Folder);
            await store.DeleteAsync(NotebookStore.Id(_session.Folder), Notes?.LastSaved, recordings.DeleteSession);
#else
            await transfer.ForgetAsync(_session.Folder);
            recordings.DeleteSession(_session.Folder);
#endif
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException
#if WINDOWS
                                   or NotebookException
#endif
                                  )
        {
            Status = "De sessie kon niet volledig worden verwijderd.";
#if WINDOWS
            if (Notes?.ShowsNotes == true)
                await page.DisplayAlertAsync("Verwijderen mislukt", "Controleer de sessiemap en probeer opnieuw.", "Sluiten");
#endif
            return false;
        }
    }
}
