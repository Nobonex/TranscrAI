using TranscrAI.ViewModels;

namespace TranscrAI.Views;

public partial class SessionDetailView : ContentView
{
    public SessionDetailView() => InitializeComponent();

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
