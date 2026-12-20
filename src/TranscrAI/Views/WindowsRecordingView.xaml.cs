using System.ComponentModel;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Media;
using TranscrAI.ViewModels;
using Native = Microsoft.UI.Xaml.Controls;

namespace TranscrAI.Views;

public partial class WindowsRecordingView : ContentView
{
    private RecordingCaptureViewModel? _capture;
    private Native.ScrollViewer? _scroll;
    private long _heightChanged;
    private bool _followLatest = true;
    private bool _scrollQueued;
    private bool? _wide;

    public WindowsRecordingView() => InitializeComponent();

    protected override void OnBindingContextChanged()
    {
        base.OnBindingContextChanged();
        if (_capture is not null)
            _capture.PropertyChanged -= CaptureChanged;
        _capture = BindingContext as RecordingCaptureViewModel;
        if (_capture is not null)
        {
            _capture.PropertyChanged += CaptureChanged;
            ShowPhase(_capture);
        }
    }

    private void CaptureChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (sender is not RecordingCaptureViewModel capture)
            return;
        if (args.PropertyName == nameof(capture.Phase))
            ShowPhase(capture);
        // Duration ticks after both levels are sampled, including consecutive silent frames.
        if (args.PropertyName == nameof(capture.Duration) && capture.IsCapturing)
        {
            if (Microphone.IsVisible)
                Microphone.Sample(capture.MicrophoneLevel);
            if (Output.IsVisible)
                Output.Sample(capture.OutputLevel);
        }
    }

    private void ShowPhase(RecordingCaptureViewModel capture)
    {
        Microphone.Reset(capture.IsCapturing && capture.MicrophoneName is not null);
        Output.Reset(capture.IsCapturing && capture.OutputName is not null);
        LayoutSources();
        if (capture.IsPreparingNew)
            _followLatest = true;
        UpdateLatest();
        if (capture.ShowsSetup && Preparation.ScrollY > 0)
            _ = Preparation.ScrollToAsync(0, 0, false);
    }

    private void ResizeReadingArea(object? sender, EventArgs e) => LayoutSources();

    private void LayoutSources()
    {
        var wide = _capture?.ShowsResume == true && ReadingArea.Width >= 860 && ReadingArea.Height >= 300;
        if (_wide == wide)
            return;
        _wide = wide;
        // Keep the transcript and its scroll position intact when the meters move.
        ReadingArea.SetColumn(Sources, wide ? 1 : 0);
        ReadingArea.SetRowSpan(Sources, wide ? 3 : 1);
        ReadingArea.ColumnDefinitions[1].Width = wide ? 254 : 0;
        Sources.Padding = wide ? 16 : new Thickness(14, 10);
        Sources.Margin = wide ? new Thickness(28, 0, 0, 0) : new Thickness(0, 0, 0, 16);
        SourcesTitle.IsVisible = wide;
        Sources.ColumnDefinitions[1].Width = wide ? 0 : GridLength.Star;
        Sources.ColumnSpacing = wide ? 0 : 20;
        Sources.SetRow(SystemAudio, wide ? 2 : 1);
        Sources.SetColumn(SystemAudio, wide ? 0 : 1);
        SystemAudio.Margin = new Thickness(0, wide ? 18 : 0, 0, 0);
    }

    private void TranscriptLoaded(object? sender, EventArgs e)
    {
        if (Transcript.Width <= 0 || Transcript.Height <= 0 ||
            Transcript.Handler?.PlatformView is not Native.ItemsView view || FindScrollViewer(view) is not { } scroll)
            return;
        if (_scroll != scroll)
        {
            DetachScroll();
            _scroll = scroll;
            _heightChanged = scroll.RegisterPropertyChangedCallback(Native.ScrollViewer.ScrollableHeightProperty,
                (_, _) => FollowAfterLayout());
            scroll.ViewChanged += OnScrollChanged;
        }
        // A Teams recording may produce text before this page has ever been visible.
        // Wait for the WinUI ItemsRepeater template before observing collection changes.
        Transcript.ItemsSource = _capture?.Passages;
        FollowAfterLayout();
        UpdateLatest();
    }

    // MAUI's Windows CollectionView template uses a ScrollViewer, not ItemsView.ScrollView.
    private static Native.ScrollViewer? FindScrollViewer(Microsoft.UI.Xaml.DependencyObject root)
    {
        if (root is Native.ScrollViewer viewer)
            return viewer;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            if (FindScrollViewer(VisualTreeHelper.GetChild(root, i)) is { } child)
                return child;
        return null;
    }

    private void TranscriptUnloaded(object? sender, EventArgs e) => DetachScroll();

    private void DetachScroll()
    {
        if (_scroll is null)
            return;
        _scroll.UnregisterPropertyChangedCallback(Native.ScrollViewer.ScrollableHeightProperty, _heightChanged);
        _scroll.ViewChanged -= OnScrollChanged;
        _scroll = null;
        _scrollQueued = false;
    }

    private void OnScrollChanged(object? sender, Native.ScrollViewerViewChangedEventArgs args)
    {
        if (_scrollQueued || _scroll is not { } scroll)
            return;
        _followLatest = scroll.ScrollableHeight - scroll.VerticalOffset <= 2;
        UpdateLatest();
    }

    private void UpdateLatest() => Latest.IsVisible = _capture?.ShowsResume == true && !_followLatest;

    private void ScrollToLatest(object? sender, EventArgs e)
    {
        _followLatest = true;
        FollowAfterLayout();
        UpdateLatest();
    }

    private void FollowAfterLayout()
    {
        if (!_followLatest || _scrollQueued || _scroll is not { } scroll)
            return;
        // The virtualized list revises its height as wrapped lines come into view.
        // Wait for layout before seeking the actual end and ignore its own scroll events.
        _scrollQueued = scroll.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            if (scroll != _scroll)
                return;
            _scrollQueued = false;
            if (scroll.ScrollableHeight > scroll.VerticalOffset)
                scroll.ChangeView(null, scroll.ScrollableHeight, null, disableAnimation: true);
        });
    }
}
