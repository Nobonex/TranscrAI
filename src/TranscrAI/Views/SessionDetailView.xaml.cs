using TranscrAI.ViewModels;

namespace TranscrAI.Views;

public partial class SessionDetailView : ContentView
{
    public SessionDetailView() => InitializeComponent();

    private Editor? _passageEditor;

    private void PassageFocused(object? sender, FocusEventArgs e) => _passageEditor = sender as Editor;

    private async void AddWord(object? sender, EventArgs e)
    {
#if WINDOWS
        if (BindingContext is not SessionDetailViewModel { CanEdit: true } detail)
            return;
        TranscriptSelection? selection = null;
        var passage = _passageEditor?.BindingContext as EditablePassage;
        if (passage is not null && detail.Passages.Contains(passage) &&
            _passageEditor?.Handler?.PlatformView is Microsoft.UI.Xaml.Controls.TextBox box && box.Text == passage.Text)
            selection = TranscriptSelection.From(passage.Text, box.SelectionStart, box.SelectionLength);
        if (selection is { Length: > Services.VocabularyEntry.Limit } || selection?.Value.Any(char.IsControl) == true)
        {
            await Window!.Page!.DisplayAlertAsync("Selectie te lang",
                $"Selecteer maximaal {Services.VocabularyEntry.Limit} tekens op één regel.", "Sluiten");
            return;
        }
        if (await WindowsDictionaryView.EditAsync(this, detail.Dictionary, selection: selection, passage: passage))
            detail.WordSaved();
#else
        await Task.CompletedTask;
#endif
    }

#if WINDOWS
    internal void ShowSource(int number)
    {
        if (BindingContext is not SessionDetailViewModel detail || detail.LocateSource(number) is not { } passage)
            return;

        // The first jump can come directly from the sessions list. Wait for
        // WinUI to measure the now visible repeater before requesting a scroll.
        if (Handler?.PlatformView is not Microsoft.UI.Xaml.FrameworkElement view)
            return;
        view.LayoutUpdated += ScrollAfterLayout;
        void ScrollAfterLayout(object? sender, object args)
        {
            view.LayoutUpdated -= ScrollAfterLayout;
            if (TranscriptPassages.IsLoaded && passage.IsMatch && detail.Passages.Contains(passage))
                TranscriptPassages.ScrollTo(passage, position: ScrollToPosition.Center, animate: false);
        }
    }
#endif

    private void FindNext(object? sender, EventArgs e)
    {
        if (BindingContext is not SessionDetailViewModel detail)
            return;
        FindBox.Unfocus();
        if (detail.FindNext() is { } passage)
            TranscriptPassages.ScrollTo(passage, position: ScrollToPosition.Start, animate: false);
    }

    private void AppendPassage(object? sender, EventArgs e)
    {
        if (BindingContext is not SessionDetailViewModel { CanEdit: true, HasTranscript: true } detail)
            return;
        detail.SearchText = null;
        detail.AddPassageCommand.Execute(null);
        var passage = detail.Passages[^1];
        Dispatcher.Dispatch(() => TranscriptPassages.ScrollTo(passage, position: ScrollToPosition.End, animate: false));
    }
}
