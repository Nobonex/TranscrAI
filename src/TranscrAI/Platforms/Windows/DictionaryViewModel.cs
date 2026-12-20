using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TranscrAI.Services;

namespace TranscrAI.ViewModels;

public sealed partial class DictionaryViewModel(PersonalDictionary dictionary) : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VisibleEntries), nameof(EmptyText))]
    public partial string? Search { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string? Error { get; private set; }
    public bool HasError => Error is not null;
    public string EmptyText => string.IsNullOrWhiteSpace(Search) ? "Nog geen woorden" : "Geen woorden gevonden";
    internal bool Contains(VocabularyEntry entry) => dictionary.Current.Entries.Any(item => item.Word == entry.Word &&
        string.Equals(item.HeardAs, entry.HeardAs, StringComparison.OrdinalIgnoreCase));

    public VocabularyEntry[] VisibleEntries
    {
        get
        {
            var query = Search?.Trim();
            return dictionary.Current.Entries.Where(item => string.IsNullOrEmpty(query) ||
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
            await dictionary.LoadAsync();
            Error = null;
            OnPropertyChanged(nameof(VisibleEntries));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            Error = "Woordenboek niet leesbaar. Controleer woordenboek.json in de appgegevens.";
        }
    }

    internal async Task<string?> SaveAsync(VocabularyEntry? previous, VocabularyEntry? replacement)
    {
        try
        {
            await dictionary.UpdateAsync(previous, replacement);
            Error = null;
            OnPropertyChanged(nameof(VisibleEntries));
            return null;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { return ex.Message; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return "Opslaan mislukt. Controleer woordenboek.json en de toegang tot de appgegevens.";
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
