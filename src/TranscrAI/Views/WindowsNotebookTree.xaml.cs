using TranscrAI.ViewModels;
using WinXaml = Microsoft.UI.Xaml;

namespace TranscrAI.Views;

public partial class WindowsNotebookTree : ContentView
{
    public WindowsNotebookTree()
    {
        InitializeComponent();
        Outline.PropertyChanging += (_, args) =>
        {
            if (args.PropertyName == nameof(Outline.ItemsSource))
                PrepareForRebind();
        };
    }

    // MAUI's keyboard focus helper tries to scroll to the old row while
    // WinUI is recycling it. Allow tabbing back in after the layout pass.
    private void PrepareForRebind()
    {
        if (Outline.Handler?.PlatformView is not WinXaml.Controls.ItemsView { IsTabStop: true, IsLoaded: true } list)
            return;
        list.IsTabStop = false;
        list.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,
            () => list.IsTabStop = true);
    }

    private async void NewProject(object? sender, EventArgs args)
    {
        if (Window?.Page is MainPage page)
            await page.ViewModel.NotebookActionAsync(() => EditAsync(page, null));
    }

    private static async Task EditAsync(MainPage page, NotebookRow? row)
    {
        var title = await page.DisplayPromptAsync(row is null ? "Nieuw project" : "Project hernoemen", "",
            row is null ? "Maken" : "Opslaan", "Annuleren", "Projectnaam", 120, initialValue: row?.Title ?? "");
        if (title is not null)
            await page.ViewModel.Book.SaveProjectAsync(row?.Id, title);
    }

    private async void ProjectOptions(object? sender, EventArgs args)
    {
        if (Window?.Page is not MainPage page || sender is not Button { BindingContext: NotebookRow { CanManage: true } row })
            return;
        var workspace = page.ViewModel;
        await workspace.NotebookActionAsync(async () =>
        {
            var choice = await page.DisplayActionSheetAsync(row.Title, "Annuleren", "Project verwijderen", "Project hernoemen");
            if (choice == "Project hernoemen")
                await EditAsync(page, row);
            if (choice == "Project verwijderen" && await page.DisplayAlertAsync("Project verwijderen?",
                $"De pagina’s van ‘{row.Title}’ gaan met hun subpagina’s naar Losse notities. Opnames worden losgekoppeld. MCP-toegang vervalt.",
                "Verwijderen", "Annuleren"))
                await workspace.Book.DeleteProjectAsync(row.Id);
        });
    }
}
