using TranscrAI.Services;
using TranscrAI.ViewModels;
using Native = Microsoft.UI.Xaml.Controls;
using WinXaml = Microsoft.UI.Xaml;

namespace TranscrAI.Views;

public partial class WindowsNotebookPage : ContentView
{
    public WindowsNotebookPage()
    {
        InitializeComponent();
        PageTitle.SizeChanged += (_, _) => PageTitle.FontSize = PageTitle.Width < 440 ? 24 : 32;
    }

    private void StyleTitle(object? sender, EventArgs args)
    {
        WindowsNotebookView.StyleTextBox(sender, args);
        if (sender is Entry { Handler.PlatformView: Native.TextBox box })
            box.TextWrapping = WinXaml.TextWrapping.Wrap;
    }

    private void TitleCompleted(object? sender, EventArgs args) => PageBook.FocusNotes();

    private async void Options(object? sender, EventArgs args)
    {
        if (Window?.Page is not MainPage page)
            return;
        var workspace = page.ViewModel;
        var book = workspace.Book;
        await workspace.NotebookActionAsync(async () =>
        {
            if (book.Current is not { } note)
                return;
            var title = note.Snapshot.DisplayTitle();
            var choice = await page.DisplayActionSheetAsync(title, "Annuleren", note.Unreadable ? null : "Pagina verwijderen",
                "Subpagina toevoegen", "Verplaatsen");
            if (choice == "Subpagina toevoegen")
                await book.NewAsync(note.Id);
            if (choice == "Verplaatsen")
                await MoveAsync(page, book, note.Id);
            if (choice == "Pagina verwijderen")
            {
                var warning = $"‘{title}’ wordt definitief verwijderd. Subpagina’s blijven bij Losse notities.";
                if (book.HasRecording)
                    warning += " De opname en het transcript blijven bewaard.";
                if (await page.DisplayAlertAsync("Pagina verwijderen?", warning, "Verwijderen", "Annuleren"))
                    await workspace.DeletePageAsync();
            }
        });
    }

    private async Task MoveAsync(MainPage page, NotebookViewModel book, Guid id)
    {
        if (Handler?.PlatformView is not WinXaml.FrameworkElement native)
            return;
        var destinations = book.Destinations(id).ToArray();
        if (destinations.Length == 0)
        {
            await page.DisplayAlertAsync("Geen andere bestemming", "Maak eerst een project of een andere pagina aan.", "Sluiten");
            return;
        }
        var filter = new Native.TextBox { PlaceholderText = "Project of pagina zoeken" };
        // WinUI automation can loop over duplicate string items. Bind the
        // rows by identity and keep selection independent of the visible text.
        var list = new Native.ListView
        {
            SelectionMode = Native.ListViewSelectionMode.Single,
            ItemTemplate = (WinXaml.DataTemplate)WinXaml.Application.Current.Resources["NotebookDestination"]
        };
        var empty = new Native.TextBlock { Text = "Geen resultaten", Margin = new WinXaml.Thickness(16, 8, 0, 0) };
        var results = new Native.Grid { Height = 210, Children = { list, empty } };
        var dialog = new Native.ContentDialog
        {
            XamlRoot = native.XamlRoot, Title = "Verplaatsen naar", PrimaryButtonText = "Verplaatsen",
            CloseButtonText = "Annuleren", IsPrimaryButtonEnabled = false,
            RequestedTheme = native.ActualTheme,
            Content = new Native.StackPanel { Spacing = 8, Width = 380, Children = { filter, results } }
        };
        void Filter()
        {
            var term = filter.Text.Trim();
            var matches = destinations.Where(row => row.Path.Contains(term, StringComparison.CurrentCultureIgnoreCase)).ToArray();
            list.ItemsSource = matches;
            empty.Visibility = matches.Length == 0 ? WinXaml.Visibility.Visible : WinXaml.Visibility.Collapsed;
            list.SelectedIndex = -1;
            dialog.IsPrimaryButtonEnabled = false;
        }
        filter.TextChanged += (_, _) => Filter();
        list.SelectionChanged += (_, _) => dialog.IsPrimaryButtonEnabled = list.SelectedIndex >= 0;
        Filter();
        if (await dialog.ShowAsync() != Native.ContentDialogResult.Primary || list.SelectedItem is not NotebookRow target)
            return;
        var parent = target.Id;
        var project = book.ProjectOf(parent);
        if (project is { Access: not NotebookAccess.Private } && project.Id != book.ProjectOf(id)?.Id)
        {
            var rights = project.Access == NotebookAccess.Write ? "lezen en bewerken" : "lezen";
            if (!await page.DisplayAlertAsync($"Verplaatsen naar ‘{project.Title}’?",
                $"MCP-clients kunnen deze pagina en de subpagina’s dan {rights}.", "Verplaatsen", "Annuleren"))
                return;
        }
        await book.MoveAsync(id, parent);
    }
}
