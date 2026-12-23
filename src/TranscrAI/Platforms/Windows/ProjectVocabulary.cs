using TranscrAI.Services;

namespace TranscrAI.ViewModels;

// Selecting terms never assigns a recording to a project or changes MCP access.
internal static class ProjectVocabulary
{
    internal const string General = "Algemeen";
    internal const string ReadError = "Woordenboek niet leesbaar. Controleer het project en de woordenlijst.";

    internal static async Task<NotebookProject?> ForSessionAsync(string folder, Guid? selected)
    {
        var index = await NotebookStore.ForFolder(folder).ReadIndexAsync();
        Guid.TryParseExact(Path.GetFileName(folder), "N", out var recording);
        return index.VocabularyProject(recording, selected);
    }

    internal static async Task<(bool Accepted, NotebookProject? Project)> ChooseAsync()
    {
        var page = Application.Current!.Windows.First().Page!;
        try
        {
            var index = await new NotebookStore(FileSystem.AppDataDirectory).ReadIndexAsync();
            var choices = index.Projects.OrderBy(p => p.Title, StringComparer.CurrentCultureIgnoreCase)
                .ToDictionary(p => $"Project: {p.Title}");
            var selected = await page.DisplayActionSheetAsync("Woordenboek", "Annuleren", null,
                [General, .. choices.Keys]);
            if (selected == General)
                return (true, null);
            if (selected is not null && choices.TryGetValue(selected, out var project))
                return (true, project);
        }
        catch (Exception ex) when (NotebookStore.IsStorageError(ex))
        {
            await page.DisplayAlertAsync("Projecten niet beschikbaar", "Controleer je projectbestand en probeer opnieuw.", "Sluiten");
        }
        return (false, null);
    }
}
