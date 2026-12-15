using TranscrAI.ViewModels;

namespace TranscrAI.Views;

public partial class SessionDetailView : ContentView
{
    public SessionDetailView() => InitializeComponent();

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
