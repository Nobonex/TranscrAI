using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using TranscrAI.Services;

namespace TranscrAI.ViewModels;

public partial class SessionsViewModel
{
    private CancellationTokenSource? _search;
    private string? _selectedFolder;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EmptyText))]
    public partial bool Searching { get; private set; }

    internal void Highlight(string? folder)
    {
        _selectedFolder = folder;
        foreach (var row in _sessions)
            row.IsCurrent = row.Recording.Folder == folder;
    }

    internal void UpdateNote(SessionNotesViewModel editor, SessionNote note)
    {
        var index = Array.FindIndex(_sessions, row => row.Recording.Folder == editor.Folder);
        if (index >= 0)
        {
            var old = _sessions[index].Recording;
            var updated = editor.IsStandalone ? note.AsRecording(editor.Folder) : old with { HasNotes = true };
            if (old == updated)
            {
                // A body-only edit can add or remove a hit without changing the
                // row. Keep existing results visible until the new search ends.
                if (Search?.Trim() is { Length: > 0 } term && !_sessions[index].Matches(term))
                    SearchContents(term);
                return;
            }
            var replacement = new SavedSessionRow(updated) { IsCurrent = editor.Folder == _selectedFolder };
            _sessions[index] = replacement;
            if (string.IsNullOrWhiteSpace(Search))
            {
                // Editing the first line of an untitled note must not scroll
                // both session lists back to the top on every autosave.
                _noteRevision++;
                VisibleSessions[index] = replacement;
                return;
            }
        }
        else if (editor.IsStandalone)
        {
            _sessions = [new SavedSessionRow(note.AsRecording(editor.Folder)), .. _sessions];
        }
        else
            return; // A just-finished recording is discovered from its own manifest.
        _noteRevision++;
        Filter();
    }

    // Keep the immediate metadata matches. Search the bodies off the UI thread
    // without holding every transcript in memory or creating a second local index.
    private void SearchContents(string? term)
    {
        Highlight(_selectedFolder);
        _search?.Cancel();
        _search = null;
        Searching = false;
        if (!string.IsNullOrEmpty(term) && _sessions.Length > 0)
            _ = SearchAsync(term, _sessions);
    }

    private async Task SearchAsync(string term, SavedSessionRow[] rows)
    {
        using var search = _search = new CancellationTokenSource();
        Searching = true;
        try
        {
            await Task.Delay(250, search.Token);
            var results = await Task.Run(async () =>
            {
                var hits = new List<SavedSessionRow>();
                foreach (var row in rows)
                {
                    search.Token.ThrowIfCancellationRequested();
                    if (row.Matches(term) || await ContainsTextAsync(row, term))
                        hits.Add(row);
                }
                return hits;
            }, search.Token);
            if (!search.IsCancellationRequested)
                ShowRows(results);
        }
        catch (OperationCanceledException) when (search.IsCancellationRequested) { }
        finally
        {
            if (_search == search)
            {
                _search = null;
                Searching = false;
            }
        }
    }

    private async Task<bool> ContainsTextAsync(SavedSessionRow row, string term)
    {
        var folder = row.Recording.Folder;
        if (row.Recording.HasNotes)
        {
            try
            {
                var note = await SessionNote.ReadAsync(folder);
                if (note?.Text.Contains(term, StringComparison.CurrentCultureIgnoreCase) == true)
                    return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException) { }
        }
        if (!row.HasTranscript)
            return false;
        try
        {
            var transcript = await recordings.LoadTranscriptAsync(folder);
            return transcript?.Segments?.Any(segment =>
                segment?.Text?.Contains(term, StringComparison.CurrentCultureIgnoreCase) == true) == true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return false; }
    }
}
