using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TranscrAI.Services;

namespace TranscrAI.ViewModels;

public partial class WorkspaceViewModel
{
    private string? ActiveFolder => Capture.IsRecordingOrFinishing ? Capture.Folder : null;
    public bool ShowsNotebook => Section == WorkspaceSection.Notebook;
    public NotebookViewModel Book { get; } = new(new NotebookStore(FileSystem.AppDataDirectory));
    public NotebookSharingViewModel Sharing { get; } = new(new NotebookStore(FileSystem.AppDataDirectory), files, capture);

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
            // A project may have been renamed or removed in the notebook.
            if (leavingNotebook && (ShowsDetail || ShowsRecording))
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

    internal async Task MovePageAsync(Guid id, NotebookDrop drop)
    {
        var project = Book.ProjectOf(drop.Parent);
        if (project is { Access: not NotebookAccess.Private } && project.Id != Book.ProjectOf(id)?.Id)
        {
            var rights = project.Access == NotebookAccess.Write ? "lezen en bewerken" : "lezen";
            if (!await Application.Current!.Windows.First().Page!.DisplayAlertAsync($"Verplaatsen naar ‘{project.Title}’?",
                $"MCP-clients kunnen deze pagina en de subpagina’s dan {rights}.", "Verplaatsen", "Annuleren"))
                return;
        }
        await Book.MoveAsync(id, drop);
    }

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

    internal void HighlightSession() =>
        Sessions.Highlight(ShowsDetail ? Detail.Notes?.Folder : ShowsRecording ? Capture.Notes?.Folder : null);

    [RelayCommand]
    private Task ChooseRecordingProjectAsync() => SwitchAsync(async () =>
    {
        if (!(ShowsDetail || (ShowsRecording && Capture.ShowsNewRecording)) || Sessions.Selected is not { } row)
            return;
        var page = Application.Current!.Windows.First().Page!;
        var store = NotebookStore.ForFolder(row.Recording.Folder);
        try
        {
            var id = NotebookStore.Id(row.Recording.Folder);
            var index = await store.ReadIndexAsync();
            var current = index.RecordingProject(id);
            var choices = index.Projects.Where(p => p != current)
                .OrderBy(p => p.Title, StringComparer.CurrentCultureIgnoreCase)
                .ToDictionary(p => $"Project: {p.Title}");
            var choice = await page.DisplayActionSheetAsync(current?.Title ?? "Project koppelen", "Annuleren",
                current is null ? null : "Project loskoppelen", [.. choices.Keys, "Nieuw project"]);
            NotebookProject? destination = null;
            if (choice == "Nieuw project")
            {
                var name = await page.DisplayPromptAsync("Nieuw project", "", "Maken", "Annuleren", "Projectnaam", 120);
                if (name is null)
                    return;
                destination = await store.SaveProjectAsync(null, name);
            }
            else if (choice is null || (choice != "Project loskoppelen" && !choices.TryGetValue(choice, out destination)))
                return;
            if (destination is { Access: not NotebookAccess.Private } &&
                !await page.DisplayAlertAsync($"Opname koppelen aan ‘{destination.Title}’?",
                    "MCP-clients kunnen het transcript en latere wijzigingen lezen en doorsturen naar een AI-dienst.",
                    "Koppelen", "Annuleren"))
                return;
            await store.AssignRecordingAsync(id, current, destination);
            await ReloadSessionsAsync();
        }
        catch (Exception ex) when (ex is NotebookException || NotebookStore.IsStorageError(ex))
        {
            await page.DisplayAlertAsync("Opname niet gekoppeld", ex is NotebookException ? ex.Message :
                "Controleer het projectbestand en probeer opnieuw.", "Sluiten");
        }
    });

    internal async Task<bool> FlushNotesAsync()
    {
        if (Capture.Notes is { } notes && (ShowsRecording || notes.IsDirty) && !await notes.FlushAsync())
            return false;
        if (ShowsNotebook && Book.Current is { } page)
            return await page.FlushAsync();
        return !ShowsDetail || await Detail.FlushNotesAsync();
    }
}
