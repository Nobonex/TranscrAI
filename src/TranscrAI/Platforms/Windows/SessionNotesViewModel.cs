using System.Text.Json;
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
    private DateTimeOffset _createdAt;
    private CancellationTokenSource? _pending;
    private long _edit;
    private long _saved;
    private bool _newFolder;
    private bool _exists;
    private bool _loading;

    internal SessionNotesViewModel(string folder, DateTimeOffset createdAt, bool standalone = false,
        bool newFolder = false, string title = "")
    {
        Folder = folder;
        _createdAt = createdAt;
        _newFolder = newFolder;
        IsStandalone = standalone;
        _loading = true;
        Title = title;
        _loading = false;
        Page = standalone ? NotebookPage.Notes : NotebookPage.Transcript;
    }

    internal string Folder { get; }
    internal bool IsNewNote => _newFolder;
    internal bool IsDirty => _edit != _saved;
    internal event Action<SessionNotesViewModel, SessionNote>? Saved;
    internal SessionNote Snapshot => new(Title ?? "", Text ?? "", _createdAt);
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
    [NotifyPropertyChangedFor(nameof(ReadOnly), nameof(DictationLabel))]
    public partial bool Dictating { get; internal set; }

    public bool ReadOnly => Unreadable || Dictating;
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
    partial void OnTextChanged(string value) => Edited();

    internal async Task LoadAsync()
    {
        _loading = true;
        try
        {
            var note = await SessionNote.ReadAsync(Folder);
            if (note is null && IsStandalone)
                throw new InvalidDataException();
            _exists = note is not null;
            if (IsStandalone && note is not null)
            {
                Title = note.Title;
                _createdAt = note.CreatedAt;
                OnPropertyChanged(nameof(Date));
            }
            Text = note?.Text ?? "";
            Unreadable = false;
            Error = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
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
        if (_pending is null)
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

    internal async Task<bool> FlushAsync()
    {
        _pending?.Cancel();
        _pending = null;
        await _writer.WaitAsync();
        try
        {
            while (IsDirty)
            {
                var version = _edit;
                var snapshot = Snapshot;
                if (_exists || !string.IsNullOrWhiteSpace(snapshot.Text) ||
                    (IsStandalone && !string.IsNullOrWhiteSpace(snapshot.Title)))
                {
                    if (_newFolder)
                        Directory.CreateDirectory(Folder);
                    await LocalJson.WriteJsonAsync(Path.Combine(Folder, SessionNote.FileName), snapshot);
                    _newFolder = false;
                    _exists = true;
                }
                _saved = version;
                Error = null;
                if (_exists && !IsDirty)
                {
                    SaveStatus = "Opgeslagen";
                    Saved?.Invoke(this, snapshot);
                }
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Error = "Notities niet opgeslagen. Controleer de vrije ruimte en schrijfrechten.";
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
