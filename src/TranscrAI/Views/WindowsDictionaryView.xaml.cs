using TranscrAI.Services;
using TranscrAI.ViewModels;
using Native = Microsoft.UI.Xaml.Controls;
using WinXaml = Microsoft.UI.Xaml;

namespace TranscrAI.Views;

public partial class WindowsDictionaryView : ContentView
{
    public WindowsDictionaryView() => InitializeComponent();

    private async void AddWord(object? sender, EventArgs e)
    {
        if (BindingContext is DictionaryViewModel dictionary && await EditAsync(this, dictionary))
            dictionary.Search = null;
    }

    private async void EditWord(object? sender, EventArgs e)
    {
        if (BindingContext is DictionaryViewModel dictionary && sender is Button { BindingContext: VocabularyEntry item })
            await EditAsync(this, dictionary, item);
    }

    internal static async Task<bool> EditAsync(VisualElement owner, DictionaryViewModel dictionary,
        VocabularyEntry? existing = null, TranscriptSelection? selection = null, EditablePassage? passage = null)
    {
        if (owner.Handler?.PlatformView is not WinXaml.FrameworkElement { XamlRoot: { } root } view)
            return false;
        var spelling = new Native.TextBox
        {
            Header = "Juiste schrijfwijze", MaxLength = VocabularyEntry.Limit,
            Text = existing?.Word ?? selection?.Value ?? "", IsSpellCheckEnabled = false
        };
        var variant = new Native.TextBox
        {
            Header = selection is null ? "Herkend als (optioneel)" : "Herkend als",
            MaxLength = VocabularyEntry.Limit, Text = existing?.HeardAs ?? selection?.Value ?? "",
            IsReadOnly = selection is not null, IsSpellCheckEnabled = false
        };
        var replace = new Native.CheckBox { Content = "Ook deze selectie vervangen", IsChecked = true };
        var error = new Native.TextBlock { TextWrapping = WinXaml.TextWrapping.Wrap, Visibility = WinXaml.Visibility.Collapsed };
        var content = new Native.StackPanel { Spacing = 12 };
        content.Children.Add(spelling);
        content.Children.Add(variant);
        if (selection is not null)
            content.Children.Add(replace);
        content.Children.Add(error);
        var dialog = new Native.ContentDialog
        {
            Title = $"{(existing is null ? "Woord toevoegen" : "Woord bewerken")} · {dictionary.Scope}",
            XamlRoot = root, RequestedTheme = view.ActualTheme, Content = content,
            PrimaryButtonText = "Opslaan", CloseButtonText = "Annuleren", DefaultButton = Native.ContentDialogButton.Primary
        };
        dialog.Opened += (_, _) =>
        {
            spelling.Focus(WinXaml.FocusState.Programmatic);
            spelling.SelectAll();
        };
        dialog.PrimaryButtonClick += async (_, args) =>
        {
            var deferral = args.GetDeferral();
            try
            {
                var item = VocabularyEntry.Create(spelling.Text, variant.Text);
                if ((selection is null || !dictionary.Contains(item)) &&
                    await dictionary.SaveAsync(existing, item) is { } problem)
                    throw new ArgumentException(problem);
                if (selection is not null && passage?.Text == selection.Source && replace.IsChecked == true)
                    passage.ApplyCorrection(selection.Replace(item.Word));
            }
            catch (ArgumentException ex)
            {
                args.Cancel = true;
                error.Text = ex.Message;
                error.Visibility = WinXaml.Visibility.Visible;
            }
            finally { deferral.Complete(); }
        };
        return await dialog.ShowAsync() == Native.ContentDialogResult.Primary;
    }
}
