using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TranscrAI.Services;

namespace TranscrAI.ViewModels;

public enum NotebookPage { Transcript, Notes, Both }

// A single editor owns a fixed session folder for its entire lifetime, including
// while the recording is paused or finishing in the background.
public sealed partial class SessionNotesViewModel : ObservableObject
{
    private readonly SemaphoreSlim _writer = new(1, 1);
    private readonly NotebookStore _store;
    private DateTimeOffset _createdAt;
    private CancellationTokenSource? _pending;
    private long _edit;
    private long _saved;
    private bool _snapshotPending;
    private bool _newFolder;
    private string? _markdown;
    private string? _document;
    private bool _loading;

    internal SessionNotesViewModel(string folder, DateTimeOffset createdAt, bool standalone = false,
        bool newFolder = false, string title = "", Guid parent = default)
    {
        Folder = folder;
        _store = NotebookStore.ForFolder(folder);
        Id = NotebookStore.Id(folder);
        DraftParent = parent;
        _createdAt = createdAt;
        _newFolder = newFolder;
        IsStandalone = standalone;
        _loading = true;
        Title = title;
        _loading = false;
        Page = standalone ? NotebookPage.Notes : NotebookPage.Transcript;
    }

    internal string Folder { get; }
    internal Guid Id { get; }
    internal Guid DraftParent { get; set; }
    internal bool IsNewNote => _newFolder;
    internal bool IsDirty => _edit != _saved;
    internal event Action<SessionNotesViewModel, SessionNote>? Saved;
    internal event Action<Guid, SessionNote>? CopySaved;
    internal event Action? Reloaded;
    // The local editor signals edits immediately. Transfer the document only
    // on autosave or before leaving, not across the process boundary per key.
    internal Func<Task>? ReadEditorAsync { get; set; }
    internal void DocumentChanged()
    {
        _snapshotPending = true;
        Edited();
    }

    private async Task ReadSnapshotAsync()
    {
        if (ReadEditorAsync is not { } read)
            return;
        // A newer change message can arrive while a snapshot is in transit.
        // Never acknowledge that edit with the older document.
        do
        {
            _snapshotPending = false;
            await read();
        } while (_snapshotPending);
    }

    internal SessionNote? LastSaved
    {
        get;
        private set
        {
            field = value;
            OnPropertyChanged(nameof(InNotebook));
        }
    }
    public bool InNotebook => LastSaved is not null;
    internal NotebookProject? SharedProject
    {
        get;
        set
        {
            if (field == value)
                return;
            field = value;
            OnPropertyChanged(nameof(IsShared));
            OnPropertyChanged(nameof(SharingDescription));
        }
    }

    public bool IsShared => SharedProject is not null;
    public string? SharingDescription => SharedProject is { } project
        ? $"MCP · {project.Title} · {(project.Access == NotebookAccess.Write ? "Lezen en bewerken" : "Alleen lezen")}"
        : null;

    internal SessionNote Snapshot => new(Title ?? "", Text ?? "", _createdAt, _markdown, _document);
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTranscriptPage))]
    public partial bool IsStandalone { get; private set; }

    public bool HasTranscriptPage => !IsStandalone;
    public string Date => _createdAt.ToLocalTime().ToString("d MMMM yyyy", System.Globalization.CultureInfo.GetCultureInfo("nl-NL"));

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsTranscript), nameof(ShowsNotes), nameof(IsSplit),
        nameof(TranscriptSelected), nameof(NotesSelected))]
    public partial NotebookPage Page { get; private set; }

    public bool ShowsTranscript => Page != NotebookPage.Notes;
    public bool ShowsNotes => Page != NotebookPage.Transcript;
    public bool TranscriptSelected => Page == NotebookPage.Transcript;
    public bool NotesSelected => Page == NotebookPage.Notes;
    public bool IsSplit => Page == NotebookPage.Both;

    [ObservableProperty]
    public partial bool CanSplit { get; internal set; }

    partial void OnCanSplitChanged(bool value)
    {
        if (!value && IsSplit)
            Page = NotebookPage.Notes;
    }

    // Removing the last recovery fragment leaves just the note. Keep this
    // editor and its pending changes instead of loading another copy from disk.
    internal void DetachRecording()
    {
        IsStandalone = true;
        CanSplit = false;
        Page = NotebookPage.Notes;
    }

    [RelayCommand]
    internal void SelectPage(NotebookPage page)
    {
        if (IsStandalone || Dictating || (page == NotebookPage.Both && !CanSplit))
            return;
        Page = page;
        if (!ShowsNotes && IsDirty)
            _ = FlushAsync();
    }

    [ObservableProperty]
    public partial string Title { get; set; } = "";

    [ObservableProperty]
    public partial string Text { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ReadOnly))]
    public partial bool Unreadable { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRetry), nameof(CopyLabel))]
    public partial bool Conflict { get; private set; }

    public bool CanRetry => !Conflict;
    public string CopyLabel => IsNewNote ? "Los bewaren" : "Kopie bewaren";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ReadOnly), nameof(DictationLabel))]
    public partial bool Dictating { get; internal set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ReadOnly))]
    public partial bool SavingCopy { get; private set; }

    public bool ReadOnly => Unreadable || Dictating || SavingCopy;
    public string DictationLabel => Dictating ? "Dictaat stoppen" : "Dicteren";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string? Error { get; private set; }

    public bool HasError => Error is not null;

    [ObservableProperty]
    public partial string? SaveStatus { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDictationStatus))]
    public partial string? DictationStatus { get; internal set; }

    public bool HasDictationStatus => !string.IsNullOrEmpty(DictationStatus);

    partial void OnTitleChanged(string value) => Edited();
    partial void OnTextChanged(string value)
    {
        if (!_loading)
        {
            _markdown = _document = null;
            Edited();
        }
    }

    internal void UpdateDocument(string text, string markdown, string document)
    {
        if (Unreadable || (Text == text && _markdown == markdown && _document == document))
            return;
        _loading = true;
        Text = text;
        _markdown = markdown;
        _document = document;
        _loading = false;
        Edited();
    }

    internal async Task LoadAsync()
    {
        _loading = true;
        try
        {
            var note = await SessionNote.ReadAsync(Folder);
            if (note is null && IsStandalone)
                throw new InvalidDataException();
            // Session details can also open a meeting note outside the tree.
            // A damaged index must not hide an otherwise readable note.
            try
            {
                var index = await _store.ReadIndexAsync();
                SharedProject = _store.HasPageAndParents(index, index.Parent(Id)) ? index.SharedProject(Id) : null;
            }
            catch (Exception ex) when (ex is NotebookException || NotebookStore.IsStorageError(ex))
            {
                SharedProject = null;
            }
            LastSaved = note;
            if (note is not null)
            {
                Title = note.Title;
                _createdAt = note.CreatedAt;
                OnPropertyChanged(nameof(Date));
            }
            Text = note?.Text ?? "";
            _markdown = note?.Markdown;
            _document = note?.Document;
            Conflict = false;
            Unreadable = false;
            Error = null;
            Reloaded?.Invoke();
        }
        catch (Exception ex) when (NotebookStore.IsStorageError(ex))
        {
            Unreadable = true;
            Error = "Notities niet leesbaar. Controleer het bestand in de sessiemap.";
        }
        finally { _loading = false; }
    }

    private void Edited()
    {
        if (_loading || Unreadable)
            return;
        _edit++;
        SaveStatus = null;
        // Bound the time to the next save even during continuous typing.
        if (_pending is null && _writer.CurrentCount != 0 && !Conflict)
            _ = SaveSoonAsync();
    }

    private async Task SaveSoonAsync()
    {
        using var delay = _pending = new CancellationTokenSource();
        try { await Task.Delay(650, delay.Token); }
        catch (OperationCanceledException) { return; }
        if (_pending != delay)
            return;
        _pending = null;
        await FlushAsync();
    }

    [RelayCommand]
    private async Task RetryAsync()
    {
        if (Unreadable)
            await LoadAsync();
        else
            await FlushAsync();
    }

    // A harness or a second window saved first. Preserve both versions without
    // granting the original project's MCP permissions to the private copy.
    [RelayCommand]
    private async Task SaveCopyAsync()
    {
        if (Conflict && _newFolder)
        {
            // No page exists yet. Keep the same editor and save the draft
            // privately if its original destination disappeared or changed.
            DraftParent = Guid.Empty;
            SharedProject = null;
            Conflict = false;
            if (await FlushAsync())
                SaveStatus = "Bewaard in Losse notities";
            return;
        }
        await _writer.WaitAsync();
        try
        {
            if (!Conflict)
                return;
            SavingCopy = true;
            await ReadSnapshotAsync();
            var edit = _edit;
            var copy = Snapshot with { Title = $"{Snapshot.DisplayTitle()} (kopie)", CreatedAt = DateTimeOffset.Now };
            var id = Guid.NewGuid();
            await _store.SaveAsync(id, copy, null, true, Guid.Empty);
            CopySaved?.Invoke(id, copy);
            if (edit != _edit)
                return;
            _saved = edit;
            Conflict = false;
            await LoadAsync();
            SaveStatus = "Kopie in Losse notities";
        }
        catch (Exception ex) when (ex is NotebookException || NotebookStore.IsStorageError(ex))
        {
            Error = "Kopie niet opgeslagen. Controleer de vrije ruimte en schrijfrechten.";
        }
        finally
        {
            SavingCopy = false;
            _writer.Release();
        }
    }

    internal async Task<bool> FlushAsync()
    {
        _pending?.Cancel();
        _pending = null;
        await _writer.WaitAsync();
        try
        {
            if (Conflict)
                return false;
            do
            {
                await ReadSnapshotAsync();
                if (!IsDirty)
                {
                    if (!Unreadable)
                        Error = null;
                    return true;
                }
                var version = _edit;
                var snapshot = Snapshot;
                if (LastSaved is not null || !string.IsNullOrWhiteSpace(snapshot.Text) ||
                    !string.IsNullOrWhiteSpace(snapshot.Markdown) ||
                    (IsStandalone && !string.IsNullOrWhiteSpace(snapshot.Title)))
                {
                    await _store.SaveAsync(Id, snapshot, LastSaved, _newFolder, DraftParent, SharedProject);
                    _newFolder = false;
                    LastSaved = snapshot;
                }
                _saved = version;
                Error = null;
                if (LastSaved is not null && !IsDirty)
                {
                    SaveStatus = "Opgeslagen";
                    Saved?.Invoke(this, snapshot);
                }
            } while (IsDirty);
            return true;
        }
        catch (Exception ex) when (NotebookStore.IsStorageError(ex) || ex is NotebookException)
        {
            Conflict = ex is NoteConflictException || (_newFolder && ex is NotebookException);
            Error = ex switch
            {
                NotebookException when _newFolder => "De bestemming is gewijzigd. Bewaar deze pagina bij Losse notities.",
                NoteConflictException => "Deze pagina is elders gewijzigd. Bewaar je tekst als kopie om de andere versie te openen.",
                NotebookException => ex.Message,
                _ => "Notities niet opgeslagen. Controleer de vrije ruimte en schrijfrechten."
            };
            Page = NotebookPage.Notes;
            return false;
        }
        finally { _writer.Release(); }
    }

    // Keep text on both sides of the caret, including a selection. Windows uses
    // UTF-16 offsets; punctuation and existing line breaks need no extra space.
    internal int Insert(int caret, string words, bool timestamp = false)
    {
        var text = Text ?? "";
        caret = Math.Clamp(caret, 0, text.Length);
        if (caret > 0 && caret < text.Length && char.IsSurrogatePair(text, caret - 1))
            caret++;
        words = words.Trim();
        if (Unreadable || words.Length == 0)
            return caret;
        if (caret > 0 && !char.IsWhiteSpace(text[caret - 1]) && !"([{".Contains(text[caret - 1]) &&
            !".,;:!?)]}".Contains(words[0]))
            words = " " + words;
        var next = caret + words.Length;
        if (timestamp || (caret < text.Length && !char.IsWhiteSpace(text[caret]) && !".,;:!?)]}".Contains(text[caret])))
            words += " ";
        Text = text.Insert(caret, words);
        return timestamp ? next + 1 : next;
    }
}
