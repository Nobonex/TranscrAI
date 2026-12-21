using System.Runtime.InteropServices;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TranscrAI.Services;

namespace TranscrAI.ViewModels;

public sealed class SharedProjectRow
{
    internal SharedProjectRow(NotebookProject project) => Project = project;
    internal NotebookProject Project { get; }
    public string Title => Project.Title;
    public string Access => Project.Access switch
    {
        NotebookAccess.Read => "Alleen lezen",
        NotebookAccess.Write => "Lezen en bewerken",
        _ => "Privé"
    };
    public string Label => $"MCP-toegang voor {Title}: {Access}";
}

public sealed partial class NotebookSharingViewModel : ObservableObject
{
    private readonly NotebookStore _store;

    internal NotebookSharingViewModel(NotebookStore store, LocalSpeechModel files, RecordingCaptureViewModel capture)
    {
        _store = store;
        Knowledge = new(store, files, capture);
    }

    public LocalKnowledgeViewModel Knowledge { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Empty))]
    public partial IReadOnlyList<SharedProjectRow> Projects { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMessage), nameof(Empty))]
    public partial string? Message { get; private set; }

    public bool HasMessage => Message is not null;
    public bool Empty => Projects.Count == 0 && !HasMessage;

    [RelayCommand]
    internal async Task ReloadAsync()
    {
        Message = null;
        try
        {
            var index = await _store.ReadIndexAsync();
            Projects = index.Projects.OrderBy(p => p.Title, StringComparer.CurrentCultureIgnoreCase)
                .Select(p => new SharedProjectRow(p)).ToArray();
        }
        catch (Exception ex) when (ex is NotebookException || NotebookStore.IsStorageError(ex))
        {
            Projects = [];
            Message = "Projecten niet geladen. Controleer de notitiebestanden en vernieuw de lijst.";
        }
    }

    [RelayCommand]
    private async Task ChooseAccessAsync(SharedProjectRow row)
    {
        if (row is null)
            return;
        var page = Application.Current!.Windows.First().Page!;
        var choice = await page.DisplayActionSheetAsync($"MCP · {row.Title}", "Annuleren", null,
            "Privé", "Alleen lezen", "Lezen en bewerken");
        var access = choice switch
        {
            "Privé" => NotebookAccess.Private,
            "Alleen lezen" => NotebookAccess.Read,
            "Lezen en bewerken" => NotebookAccess.Write,
            _ => row.Project.Access
        };
        if (access == row.Project.Access)
            return;
        if (access != NotebookAccess.Private && (access == NotebookAccess.Write || row.Project.Access == NotebookAccess.Private))
        {
            var rights = access == NotebookAccess.Write ? "lezen, toevoegen, wijzigen en verplaatsen" : "lezen";
            if (!await page.DisplayAlertAsync($"‘{row.Title}’ delen via MCP?",
                    $"Alle lokale MCP-clients kunnen de pagina’s en subpagina’s van dit project {rights}. " +
                    "Ze kunnen ook gekoppelde transcripties lezen. Dit geldt ook voor latere notities en opnames. " +
                    "Een client kan inhoud doorsturen naar een AI-dienst.",
                    choice!, "Annuleren"))
                return;
        }
        try
        {
            await _store.ChangeAccessAsync(row.Project, access);
            await ReloadAsync();
        }
        catch (Exception ex) when (ex is NotebookException || NotebookStore.IsStorageError(ex))
        {
            await ReloadAsync();
            Message = "Toegang niet gewijzigd. Controleer het project en probeer opnieuw.";
        }
    }

    [RelayCommand]
    private async Task CopyConfigurationAsync()
    {
        var page = Application.Current!.Windows.First().Page!;
        var format = await page.DisplayActionSheetAsync("MCP-configuratie kopiëren", "Annuleren", null,
            "JSON (mcpServers)", "OpenCode");
        if (format is not ("JSON (mcpServers)" or "OpenCode"))
            return;
        var command = Path.Combine(AppContext.BaseDirectory, "TranscrAI.exe");
        try
        {
            await Clipboard.Default.SetTextAsync(NotebookMcp.Configuration(command, format == "OpenCode"));
            Message = "MCP-configuratie gekopieerd";
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or UnauthorizedAccessException)
        {
            Message = "Kopiëren mislukt. Controleer het klembord en probeer opnieuw.";
        }
    }
}
