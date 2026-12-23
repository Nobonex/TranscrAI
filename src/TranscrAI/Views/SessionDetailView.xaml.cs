using TranscrAI.ViewModels;
#if WINDOWS
using Native = Microsoft.UI.Xaml.Controls;
using WinXaml = Microsoft.UI.Xaml;
#endif

namespace TranscrAI.Views;

public partial class SessionDetailView : ContentView
{
    public SessionDetailView() => InitializeComponent();

    private Editor? _passageEditor;

    private void PassageFocused(object? sender, FocusEventArgs e) => _passageEditor = sender as Editor;

    private void StylePassage(object? sender, EventArgs e)
    {
#if WINDOWS
        if (sender is not Editor { Handler.PlatformView: Native.TextBox box } editor)
            return;
        WindowsNotebookView.StyleTextBox(editor, e);
        editor.BackgroundColor = Colors.Transparent;
        editor.SetAppThemeColor(Editor.TextColorProperty, (Color)Application.Current!.Resources["LightInk"],
            (Color)Application.Current.Resources["DarkInk"]);
        // The list owns scrolling. When a recycled passage wraps onto more
        // lines, the WinUI presenter can still clip it to the previous height.
        Native.ScrollViewer.SetVerticalScrollBarVisibility(box, Native.ScrollBarVisibility.Disabled);
        box.SizeChanged += ResizePassage;
#endif
    }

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
        if (await detail.SessionDictionaryAsync() is { } target &&
            await WindowsDictionaryView.EditAsync(this, target, selection: selection, passage: passage))
            detail.WordSaved();
#else
        await Task.CompletedTask;
#endif
    }

#if WINDOWS
    internal void ResetScroll()
    {
        _passageEditor = null;
        WindowsNotebookView.TranscriptScroll(TranscriptPassages)?.ChangeView(null, 0, null, disableAnimation: true);
    }

    // Rewrapping the transcript can shrink WinUI's estimated scroll range
    // below the current offset. Keep the passage that was being read in view.
    private void KeepReadingPosition()
    {
        if (BindingContext is not SessionDetailViewModel { Notes.ShowsTranscript: true, ShowsDocuments: false } detail ||
            WindowsNotebookView.TranscriptScroll(TranscriptPassages) is not { VerticalOffset: > 0, CurrentAnchor: Native.ItemContainer top } scroll ||
            WinXaml.Media.VisualTreeHelper.GetParent(top) is not Native.ItemsRepeater list)
            return;
        var index = FirstVisible(top);
        if ((uint)index >= detail.Passages.Count)
            return;
        var passage = detail.Passages[index];
        scroll.LayoutUpdated += RestorePosition;

        int FirstVisible(Native.ItemContainer item)
        {
            var anchor = list.GetElementIndex(item);
            // WinUI can anchor to the row whose bottom touches the viewport.
            // Counting it moves the reader up by a row on every column change.
            var y = item.TransformToVisual(scroll).TransformPoint(default).Y;
            return anchor >= 0 && y + item.ActualHeight <= 0 ? anchor + 1 : anchor;
        }

        void RestorePosition(object? sender, object args)
        {
            scroll.LayoutUpdated -= RestorePosition;
            scroll.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                if (!list.IsLoaded || detail.Notes?.ShowsTranscript != true || detail.ShowsDocuments ||
                    index >= detail.Passages.Count || detail.Passages[index] != passage)
                    return;
                // Include pending measurements from ResizePassage before checking the anchor.
                scroll.UpdateLayout();
                if (scroll.CurrentAnchor is not Native.ItemContainer current || FirstVisible(current) != index)
                    TranscriptPassages.ScrollTo(index, position: ScrollToPosition.Start, animate: false);
            });
        }
    }

    private static void ResizePassage(object sender, WinXaml.SizeChangedEventArgs args)
    {
        var passage = (Native.TextBox)sender;
        if (args.NewSize.Width <= 0)
            return;
        var widthChanged = args.NewSize.Width != args.PreviousSize.Width;
        passage.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (!passage.IsLoaded || passage.ActualWidth <= 0)
                return;
            if (widthChanged)
            {
                passage.InvalidateMeasure();
                passage.Measure(new Windows.Foundation.Size(passage.ActualWidth, double.PositiveInfinity));
            }
            WinXaml.DependencyObject child = passage;
            while (WinXaml.Media.VisualTreeHelper.GetParent(child) is WinXaml.UIElement parent && parent is not Native.ItemsRepeater)
            {
                parent.InvalidateMeasure();
                if (parent is Native.ItemContainer)
                    break;
                child = parent;
            }
        });
    }

    private double _lastWidth;

    protected override void OnSizeAllocated(double width, double height)
    {
        base.OnSizeAllocated(width, height);
        if (WordButton is null || width <= 0)
            return;
        if (width != _lastWidth)
        {
            _lastWidth = width;
            KeepReadingPosition();
        }
        var compact = width < 550;
        NextButton.Text = compact ? "\uE70D" : "Volgende";
        WordButton.Text = compact ? "\uE82D" : "Woord toevoegen";
        NextButton.FontFamily = WordButton.FontFamily = compact ? "Segoe Fluent Icons" : "OpenSansSemibold";
        NextButton.Padding = WordButton.Padding = GrammarButton.Padding = new Thickness(compact ? 6 : 12, 0);
    }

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
