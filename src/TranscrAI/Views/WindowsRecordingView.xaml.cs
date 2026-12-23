using System.ComponentModel;
using Microsoft.UI.Dispatching;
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

    public WindowsRecordingView() => InitializeComponent();

    protected override void OnSizeAllocated(double width, double height)
    {
        base.OnSizeAllocated(width, height);
        SetupFields.Spacing = height < 560 ? 12 : 24;
        SetupActions.Spacing = height < 560 ? 6 : 12;
    }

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
        Notebook.ShowTimestamp(capture.ShowsResume);
        if (capture.IsPreparingNew)
            _followLatest = true;
        UpdateLatest();
        if (capture.ShowsSetup && Preparation.ScrollY > 0)
            _ = Preparation.ScrollToAsync(0, 0, false);
    }

    private void TranscriptLoaded(object? sender, EventArgs e)
    {
        if (Transcript.Width <= 0 || Transcript.Height <= 0 ||
            WindowsNotebookView.TranscriptScroll(Transcript) is not { } scroll)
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
