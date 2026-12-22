using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TranscrAI.Services;

namespace TranscrAI.ViewModels;

public partial class SessionsViewModel(LocalRecordings recordings) : ObservableObject
{
    private SavedSessionRow[] _sessions = [];

    public ObservableCollection<SavedSessionRow> VisibleSessions { get; } = [];

    [ObservableProperty]
    public partial string? Search { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMessage))]
    public partial string? Message { get; private set; }

    public bool HasMessage => Message is not null;
    public bool CanSearch => _sessions.Length > 0 || !string.IsNullOrEmpty(Search);
    public bool HasResults => VisibleSessions.Count > 0;
#if WINDOWS
    public string EmptyText => HasMessage || Searching ? "" : _sessions.Length == 0
        ? "Nog geen opnames" : "Geen resultaten";
#else
    public string EmptyText => HasMessage ? "" : _sessions.Length == 0 ? "Nog geen opnames" : "Geen resultaten";
#endif

#if WINDOWS
    private int _reload;

    [RelayCommand(AllowConcurrentExecutions = true)]
#else
    [RelayCommand]
#endif
    private async Task ReloadAsync(string? activeFolder)
    {
#if WINDOWS
        var request = ++_reload;
#endif
        Message = null;
        try
        {
            var loaded = await recordings.ListAsync(activeFolder);
#if WINDOWS
            NotebookIndex? index = null;
            try { index = await new NotebookStore(FileSystem.AppDataDirectory).ReadIndexAsync(); }
            catch (Exception ex) when (ex is NotebookException || NotebookStore.IsStorageError(ex)) { }
            if (request != _reload)
                return;
            if (index is null)
                Message = "Projecten niet geladen. Controleer het projectbestand en open Sessies opnieuw.";
            _sessions = loaded.Select(recording => new SavedSessionRow(recording)
            {
                Project = index?.RecordingProject(NotebookStore.Id(recording.Folder))
            }).ToArray();
#else
            _sessions = loaded.Select(recording => new SavedSessionRow(recording)).ToArray();
#endif
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
#if WINDOWS
            if (request != _reload)
                return;
#endif
            Message = "De lokale sessies konden niet worden gelezen.";
            _sessions = [];
        }

        Filter();
    }

    [RelayCommand]
    private async Task OpenFolderAsync(SavedSessionRow? row)
    {
        if (row is not null)
            Message = await recordings.OpenFolderAsync(row.Recording.Folder)
                ? null
                : "De sessiemap kon niet worden geopend.";
    }

    partial void OnSearchChanged(string? value) => Filter();

    private void Filter()
    {
        var term = Search?.Trim();
#if WINDOWS
        SearchContents(term);
#endif
        ShowRows(_sessions.Where(row => string.IsNullOrEmpty(term) || row.Matches(term)));
    }

    private void ShowRows(IEnumerable<SavedSessionRow> rows)
    {
        VisibleSessions.Clear();
        foreach (var row in rows)
            VisibleSessions.Add(row);
        OnPropertyChanged(nameof(CanSearch));
        OnPropertyChanged(nameof(HasResults));
        OnPropertyChanged(nameof(EmptyText));
    }
}

public sealed partial class SavedSessionRow(LocalRecording recording) : ObservableObject
{
    private static readonly CultureInfo Dutch = CultureInfo.GetCultureInfo("nl-NL");

    internal LocalRecording Recording { get; } = recording;
    public string Title => Recording.Title;
    public string Date { get; } = recording.CreatedAt.ToLocalTime().ToString("dd MMM yyyy, HH:mm", Dutch);
    public string Duration => Recording.Duration == TimeSpan.Zero ? "—" : Recording.Duration.ToString(@"hh\:mm\:ss");
    public string Status => Recording.Status;
#if WINDOWS
    internal NotebookProject? Project { get; init; }
    public string ShortSummary => $"{Recording.CreatedAt.ToLocalTime().ToString("d MMM", Dutch)} · {Project?.Title ?? Status}";
    public string? ProjectTitle => Project?.Title;
    public bool HasProject => Project is not null;
    public string ListDate => Recording.CreatedAt.LocalDateTime.Date == DateTime.Today
        ? $"Vandaag, {Recording.CreatedAt.LocalDateTime:HH:mm}" : Date;
    public string ListDuration => Recording.Duration > TimeSpan.Zero && Recording.Duration.TotalHours < 1
        ? Recording.Duration.ToString(@"mm\:ss") : Duration;
#endif
    public string Summary
    {
        get
        {
            var local = Recording.CreatedAt.LocalDateTime;
            var date = local.Date == DateTime.Today ? $"Vandaag, {local:HH:mm}" : Date;
            var duration = Recording.Duration.TotalHours < 1 ? Recording.Duration.ToString(@"mm\:ss") : Duration;
            return Recording.Duration == TimeSpan.Zero ? $"{date} · {Status}" : $"{date} · {duration} · {Status}";
        }
    }
    public bool HasTranscript => Recording.Status is "Transcript" or "Concept";

    [ObservableProperty]
    public partial bool IsCurrent { get; internal set; }

    internal bool Matches(string term) =>
#if WINDOWS
        Project?.Title.Contains(term, StringComparison.CurrentCultureIgnoreCase) == true ||
#endif
        Title.Contains(term, StringComparison.CurrentCultureIgnoreCase) ||
        Date.Contains(term, StringComparison.CurrentCultureIgnoreCase) ||
        Summary.Contains(term, StringComparison.CurrentCultureIgnoreCase);
}
