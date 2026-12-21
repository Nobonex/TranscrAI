using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TranscrAI.Services;

namespace TranscrAI.ViewModels;

public partial class WorkspaceViewModel
{
    private SessionNotesViewModel? _selectedNotes;
    private string? ActiveFolder => Capture.IsRecordingOrFinishing ? Capture.Folder : null;
    public bool ShowsNotebook => Section == WorkspaceSection.Notebook;
    public NotebookViewModel Book { get; } = new(new NotebookStore(FileSystem.AppDataDirectory));
    public NotebookSharingViewModel Sharing { get; } = new(new NotebookStore(FileSystem.AppDataDirectory));

    [ObservableProperty]
    public partial bool Switching { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ProjectsLabel), nameof(ProjectsIcon))]
    public partial bool ProjectsVisible { get; private set; } = true;

    public string ProjectsLabel => ProjectsVisible ? "Projecten verbergen" : "Projecten tonen";
    public string ProjectsIcon => ProjectsVisible ? "\uE89F" : "\uE8A0";

    [RelayCommand]
    private void ToggleProjects() => ProjectsVisible = !ProjectsVisible;

    // The session list stays interactive beside the editor. Serialize commands
    // across buttons so two rapid selections cannot replace a pending edit.
    private async Task SwitchAsync(Func<Task> change)
    {
        if (Switching || ShowsWizard)
            return;
        Switching = true;
        try
        {
            if (Capture.DictatingNote)
                await Capture.StopDictationAsync();
            if (ShowsNotebook && Book.Current is { } current && !await current.FlushAsync())
                return;
            var leavingNotebook = ShowsNotebook;
            await change();
            // Keep the side list in a recording up to date, including linked
            // notes which must remain recording rows after editing in the tree.
            if (leavingNotebook && !ShowsNotebook && !ShowsSessions)
                await ReloadSessionsAsync();
        }
        finally { Switching = false; }
    }

    private async Task<bool> LeaveRecordingAsync()
    {
        await Capture.Setup.StopDeviceWorkAsync();
        return Capture.Notes is not { } notes || await notes.FlushAsync();
    }

    private async Task<bool> CanOpenSessionAsync()
    {
        if (Detail.Busy || Detail.Documents.Busy || (ShowsRecording && !await LeaveRecordingAsync()))
            return false;
        if (!ShowsDetail)
            return true;
        if (!await Detail.TryLeaveAsync())
            return false;
        Detail.ClosePlayback();
        return true;
    }

    [RelayCommand]
    private Task NewNoteAsync() => SwitchAsync(async () =>
    {
        if (!await CanOpenSessionAsync())
            return;
        if (!ShowsNotebook)
        {
            Section = WorkspaceSection.Notebook;
            if (!await Book.ReloadAsync(ActiveFolder, openPage: false))
                return;
        }
        await Book.NewAsync(Guid.Empty);
    });

    [RelayCommand]
    private Task OpenInNotebookAsync() => SwitchAsync(async () =>
    {
        if (!ShowsDetail || Detail.Notes is not { } note || !await CanOpenSessionAsync())
            return;
        Book.Search = null;
        Section = WorkspaceSection.Notebook;
        await Book.ReloadAsync(ActiveFolder, note.Id);
    });

    [RelayCommand]
    private Task OpenRecordingAsync() => NotebookActionAsync(async () =>
    {
        if (!Book.HasRecording || Book.Current is not { } note)
            return;
        var session = await LocalRecordings.ReadAsync(new DirectoryInfo(note.Folder));
        if (session is null || session.IsNote)
            throw new NotebookException("De opname bestaat niet meer. Vernieuw de lijst.");
        await LoadSessionCoreAsync(session);
    });

    [RelayCommand]
    private Task RefreshNotebookAsync() => NotebookActionAsync(() => Book.ReloadAsync(ActiveFolder));

    [RelayCommand]
    private Task OpenPageAsync(NotebookRow row) => NotebookActionAsync(async () =>
    {
        if (row.IsProject)
            Book.Toggle(row.Id);
        else if (!row.IsCurrent)
            await Book.OpenAsync(row.Id);
    });

    [RelayCommand]
    private Task ToggleBranchAsync(NotebookRow row) => NotebookActionAsync(() =>
    {
        Book.Toggle(row.Id);
        return Task.CompletedTask;
    });

    [RelayCommand]
    private Task AddPageAsync(NotebookRow row) => NotebookActionAsync(() => Book.NewAsync(row.Id));

    internal Task DeletePageAsync() => Book.DeleteCurrentAsync(ActiveFolder);

    internal Task NotebookActionAsync(Func<Task> action) => SwitchAsync(async () =>
    {
        if (!ShowsNotebook)
            return;
        try { await action(); }
        catch (Exception ex) when (ex is NotebookException || NotebookStore.IsStorageError(ex))
        {
            var message = ex switch
            {
                NoteConflictException => "Deze pagina is elders gewijzigd. Vernieuw de lijst en probeer opnieuw.",
                NotebookException => ex.Message,
                _ => "Controleer de notitiebestanden en schrijfrechten en probeer opnieuw."
            };
            await Application.Current!.Windows.First().Page!.DisplayAlertAsync("Wijziging niet opgeslagen", message, "Sluiten");
        }
    });

    internal void SelectNotes()
    {
        var current = ShowsDetail ? Detail.Notes : ShowsRecording ? Capture.Notes : null;
        if (_selectedNotes != current)
        {
            if (_selectedNotes is not null)
                _selectedNotes.Saved -= NoteSaved;
            _selectedNotes = current;
            if (current is not null)
                current.Saved += NoteSaved;
        }
        Sessions.Highlight(current?.Folder);
    }

    private void NoteSaved(SessionNotesViewModel editor, SessionNote note)
    {
        if (Capture.IsRecordingOrFinishing && editor == Capture.Notes)
            return;
        Sessions.UpdateNote(editor, note);
    }

    private void ShowMatchingNotes()
    {
        if (Detail.Notes is { TranscriptSelected: true } notes && Sessions.Search?.Trim() is { Length: > 0 } term &&
            notes.Text.Contains(term, StringComparison.CurrentCultureIgnoreCase))
            notes.SelectPage(NotebookPage.Notes);
    }

    internal async Task<bool> FlushNotesAsync()
    {
        if (Capture.Notes is { } notes && (ShowsRecording || notes.IsDirty) && !await notes.FlushAsync())
            return false;
        if (ShowsNotebook && Book.Current is { } page)
            return await page.FlushAsync();
        return !ShowsDetail || await Detail.FlushNotesAsync();
    }
}
