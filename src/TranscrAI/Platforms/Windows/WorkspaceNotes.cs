using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TranscrAI.Services;

namespace TranscrAI.ViewModels;

public partial class WorkspaceViewModel
{
    private SessionNotesViewModel? _selectedNotes;

    [ObservableProperty]
    public partial bool Switching { get; private set; }

    // The session list stays interactive beside the editor. Serialize commands
    // across buttons so two rapid selections cannot replace a pending edit.
    private async Task SwitchAsync(Func<Task> change)
    {
        if (Switching || ShowsWizard)
            return;
        Switching = true;
        try
        {
            if (Capture.Dictating)
                await Capture.StopDictationAsync();
            await change();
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
        return !ShowsDetail || await Detail.TryLeaveAsync();
    }

    [RelayCommand]
    private Task NewNoteAsync() => SwitchAsync(async () =>
    {
        if (!await CanOpenSessionAsync())
            return;
        Detail.NewNote();
        Section = WorkspaceSection.SessionDetail;
        SelectNotes();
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
        if (Capture.Notes is { IsDirty: true } notes && !await notes.FlushAsync())
            return false;
        return !ShowsDetail || await Detail.FlushNotesAsync();
    }
}
