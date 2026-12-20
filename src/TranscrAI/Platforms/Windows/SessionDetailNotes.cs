using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using TranscrAI.Services;

namespace TranscrAI.ViewModels;

public partial class SessionDetailViewModel
{
    internal event Action? SessionUpdated;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Breadcrumb), nameof(SessionDate))]
    public partial SessionNotesViewModel? Notes { get; private set; }

    public string SessionDate => _session is { Duration: var duration } && duration > TimeSpan.Zero
        ? $"{Notes?.Date}   ·   {duration:hh\\:mm\\:ss}" : Notes?.Date ?? "";

    public bool CanUseAudio => Notes?.Dictating != true;

    public string Breadcrumb => Notes is { IsStandalone: true } note
        ? $"Notities / {note.Snapshot.DisplayTitle()}"
        : $"Sessies / {Title ?? "Opname"} / {(ShowsDocuments ? "Documenten" : Notes?.Page switch
        {
            NotebookPage.Notes => "Mijn notities",
            NotebookPage.Both => "Transcript en notities",
            _ => "Transcript"
        })}";

    partial void OnNotesChanged(SessionNotesViewModel? oldValue, SessionNotesViewModel? newValue)
    {
        if (oldValue is not null)
            oldValue.PropertyChanged -= NoteChanged;
        if (newValue is not null)
            newValue.PropertyChanged += NoteChanged;
    }

    private void NoteChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(SessionNotesViewModel.Title) or nameof(SessionNotesViewModel.Page)
            or nameof(SessionNotesViewModel.IsStandalone) ||
            (args.PropertyName == nameof(SessionNotesViewModel.Text) && Notes?.IsStandalone == true && string.IsNullOrWhiteSpace(Notes.Title)))
            OnPropertyChanged(nameof(Breadcrumb));
        if (args.PropertyName == nameof(SessionNotesViewModel.Unreadable) && Notes?.Unreadable == false)
            SessionUpdated?.Invoke();
        if (args.PropertyName == nameof(SessionNotesViewModel.Dictating))
        {
            // Keep the transcript readable, selectable and searchable during dictation.
            OnPropertyChanged(nameof(CanUseAudio));
            OnPropertyChanged(nameof(TranscriptReadOnly));
            OnPropertyChanged(nameof(CanEdit));
            OnPropertyChanged(nameof(CanRecover));
            SaveCommand.NotifyCanExecuteChanged();
            RecoverCommand.NotifyCanExecuteChanged();
            OpenDocumentsCommand.NotifyCanExecuteChanged();
            ToggleGrammarCommand.NotifyCanExecuteChanged();
        }
    }

    internal void NewNote()
    {
        var session = new LocalRecording("", DateTimeOffset.Now, TimeSpan.Zero, "Notitie", recordings.NewFolder());
        OpenNote(session, new SessionNotesViewModel(session.Folder, session.CreatedAt, standalone: true, newFolder: true));
    }

    private void OpenNote(LocalRecording session, SessionNotesViewModel editor)
    {
        ClosePlayback();
        _session = session;
        _saved = null;
        _manifest = null;
        HasEdits = false;
        SearchText = Status = AudioStatus = AudioFile = Title = null;
        AudioFiles = [];
        ShowsDocuments = false;
        Passages.Clear();
        Notes = editor;
        NotifyTranscript();
    }

    internal async Task<bool> FlushNotesAsync() => Notes is null || await Notes.FlushAsync();
}
