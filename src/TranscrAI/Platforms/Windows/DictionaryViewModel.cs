using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TranscrAI.Services;

namespace TranscrAI.ViewModels;

public sealed partial class DictionaryViewModel(PersonalDictionary general) : ObservableObject
{
    private PersonalDictionary? _projectWords;
    private PersonalDictionary Active => _projectWords ?? general;
    private Guid? _project;

    [ObservableProperty]
    public partial string Scope { get; private set; } = ProjectVocabulary.General;

    [RelayCommand]
    private async Task ChooseScopeAsync()
    {
        var (accepted, project) = await ProjectVocabulary.ChooseAsync();
        if (accepted)
            await SelectAsync(project);
    }

    internal async Task SelectAsync(NotebookProject? project)
    {
        _project = project?.Id;
        _projectWords = project is null ? null : general.ForProject(project.Id);
        Scope = project is null ? ProjectVocabulary.General : $"Project: {project.Title}";
        Search = null;
        OnPropertyChanged(nameof(VisibleEntries));
        await LoadAsync();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VisibleEntries), nameof(EmptyText))]
    public partial string? Search { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string? Error { get; private set; }
    public bool HasError => Error is not null;
    public string EmptyText => string.IsNullOrWhiteSpace(Search) ? "Nog geen woorden" : "Geen woorden gevonden";
    internal bool Contains(VocabularyEntry entry) => Active.Current.Entries.Any(item => item.Word == entry.Word &&
        string.Equals(item.HeardAs, entry.HeardAs, StringComparison.OrdinalIgnoreCase));

    public VocabularyEntry[] VisibleEntries
    {
        get
        {
            var query = Search?.Trim();
            return Active.Current.Entries.Where(item => string.IsNullOrEmpty(query) ||
                    item.Word.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
                    item.HeardAs?.Contains(query, StringComparison.CurrentCultureIgnoreCase) == true)
                .OrderBy(item => item.Word, StringComparer.CurrentCultureIgnoreCase).ToArray();
        }
    }

    [RelayCommand]
    internal async Task LoadAsync()
    {
        try
        {
            if (_project is { } id)
            {
                var index = await new NotebookStore(FileSystem.AppDataDirectory).ReadIndexAsync();
                if (index.Project(id) is not { } current)
                {
                    _project = null;
                    _projectWords = null;
                    Scope = ProjectVocabulary.General;
                    Error = "Dit project bestaat niet meer. Kies een ander woordenboek.";
                    OnPropertyChanged(nameof(VisibleEntries));
                    return;
                }
                Scope = $"Project: {current.Title}";
            }
            await Active.LoadAsync();
            Error = null;
            OnPropertyChanged(nameof(VisibleEntries));
        }
        catch (Exception ex) when (NotebookStore.IsStorageError(ex) || ex is ArgumentException)
        {
            Error = ProjectVocabulary.ReadError;
        }
    }

    internal async Task<string?> SaveAsync(VocabularyEntry? previous, VocabularyEntry? replacement)
    {
        try
        {
            if (_project is { } id && _projectWords is { } words)
            {
                var store = new NotebookStore(FileSystem.AppDataDirectory);
                await store.ExclusiveAsync(async () =>
                {
                    if ((await store.ReadIndexAsync()).Project(id) is null)
                        throw new InvalidOperationException("Dit project bestaat niet meer. Kies een ander woordenboek.");
                    await words.UpdateAsync(previous, replacement);
                    return true;
                });
            }
            else
                await general.UpdateAsync(previous, replacement);
            Error = null;
            OnPropertyChanged(nameof(VisibleEntries));
            return null;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { return ex.Message; }
        catch (Exception ex) when (NotebookStore.IsStorageError(ex))
        {
            return "Opslaan mislukt. Controleer het woordenboek en de toegang tot de appgegevens.";
        }
    }

    [RelayCommand]
    private async Task RemoveAsync(VocabularyEntry item)
    {
        var page = Application.Current!.Windows.First().Page!;
        if (await page.DisplayAlertAsync($"‘{item.Word}’ verwijderen?",
                "Bestaande transcripties blijven ongewijzigd.", "Verwijderen", "Annuleren"))
            Error = await SaveAsync(item, null);
    }
}
