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

    public SavedSessionRow? Selected => _sessions.FirstOrDefault(row => row.Recording.Folder == _selectedFolder);
    public string ProjectLabel => Selected?.Project is { } project
        ? project.Access == NotebookAccess.Private ? project.Title : $"{project.Title} · MCP"
        : "Project koppelen";

    internal void Highlight(string? folder)
    {
        _selectedFolder = folder;
        foreach (var row in _sessions)
            row.IsCurrent = row.Recording.Folder == folder;
        OnPropertyChanged(nameof(ProjectLabel));
        OnPropertyChanged(nameof(Selected));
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
