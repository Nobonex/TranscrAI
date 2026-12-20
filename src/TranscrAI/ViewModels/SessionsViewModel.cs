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
    public string EmptyText => HasMessage ? "" : _sessions.Length == 0
        ? "Nog geen opnames"
        : "Geen resultaten";

    [RelayCommand]
    private async Task ReloadAsync(string? activeFolder)
    {
        Message = null;
        try
        {
            _sessions = (await recordings.ListAsync(activeFolder)).Select(recording => new SavedSessionRow(recording)).ToArray();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Message = "De lokale opnames konden niet worden gelezen.";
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
                : "De opnamemap kon niet worden geopend.";
    }

    partial void OnSearchChanged(string? value) => Filter();

    private void Filter()
    {
        var term = Search?.Trim();
        VisibleSessions.Clear();
        foreach (var row in _sessions)
        {
            if (string.IsNullOrEmpty(term) || row.Matches(term))
                VisibleSessions.Add(row);
        }
        OnPropertyChanged(nameof(CanSearch));
        OnPropertyChanged(nameof(HasResults));
        OnPropertyChanged(nameof(EmptyText));
    }
}

public sealed class SavedSessionRow(LocalRecording recording)
{
    private static readonly CultureInfo Dutch = CultureInfo.GetCultureInfo("nl-NL");

    internal LocalRecording Recording { get; } = recording;
    public string Title => Recording.Title;
    public string Date { get; } = recording.CreatedAt.ToLocalTime().ToString("dd MMM yyyy, HH:mm", Dutch);
    public string Duration => Recording.Duration == TimeSpan.Zero ? "—" : Recording.Duration.ToString(@"hh\:mm\:ss");
    public string Status => Recording.Status;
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

    internal bool Matches(string term) =>
        Title.Contains(term, StringComparison.CurrentCultureIgnoreCase) ||
        Date.Contains(term, StringComparison.CurrentCultureIgnoreCase) ||
        Summary.Contains(term, StringComparison.CurrentCultureIgnoreCase);
}
