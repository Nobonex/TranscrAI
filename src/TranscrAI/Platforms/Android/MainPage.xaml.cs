using System.Collections.Specialized;
using System.ComponentModel;
using AndroidX.RecyclerView.Widget;
using Microsoft.Maui.Platform;
using TranscrAI.ViewModels;

namespace TranscrAI;

public partial class MainPage : ContentPage
{
    private bool _followLatest = true;
    private bool _scrollQueued;

    internal WorkspaceViewModel ViewModel { get; }

    public MainPage(WorkspaceViewModel viewModel)
    {
        ViewModel = viewModel;
        if (viewModel.Capture.HasOpenRecording || viewModel.Capture.Busy)
            viewModel.Section = WorkspaceSection.Recording;
        InitializeComponent();
        BindingContext = viewModel;
        viewModel.PropertyChanged += WorkspaceChanged;
        viewModel.Transfer.ProgressChanged += viewModel.Detail.RefreshTransfer;
        viewModel.Capture.Passages.CollectionChanged += PassagesChanged;
        viewModel.Capture.PropertyChanged += CaptureChanged;
        ShowPhase();
    }

    internal void Detach()
    {
        ViewModel.PropertyChanged -= WorkspaceChanged;
        ViewModel.Transfer.ProgressChanged -= ViewModel.Detail.RefreshTransfer;
        ViewModel.Capture.Passages.CollectionChanged -= PassagesChanged;
        ViewModel.Capture.PropertyChanged -= CaptureChanged;
        // The commands survive Android activity recreation. Retire the old native
        // buttons before CanExecuteChanged can reach a destroyed activity.
        this.DisconnectHandlers();
        BindingContext = null;
    }

    private void WorkspaceChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(ViewModel.ShowsSessions) && !ViewModel.ShowsSessions)
            ViewModel.Transfer.DismissNotice();
        if (args.PropertyName == nameof(ViewModel.ShowsRecording) && ViewModel.ShowsRecording)
            FollowLatest();
    }

    private void PassagesChanged(object? sender, NotifyCollectionChangedEventArgs e) => FollowLatest();

    private async void CaptureChanged(object? sender, PropertyChangedEventArgs args)
    {
        var capture = ViewModel.Capture;
        switch (args.PropertyName)
        {
            case nameof(capture.Phase):
                ShowPhase();
                break;
            case nameof(capture.Duration) when capture.IsCapturing && ViewModel.ShowsRecording:
                if (Microphone.IsVisible)
                    Microphone.Sample(capture.MicrophoneLevel);
                if (Output.IsVisible)
                    Output.Sample(capture.OutputLevel);
                break;
            case nameof(capture.IsRecordingOrFinishing):
                ViewModel.RefreshRecordingShortcut();
                break;
            case nameof(capture.Busy) when !capture.Busy && capture.ShowsNewRecording:
                if (ViewModel.ShowsSessions)
                    await ViewModel.ReloadSessionsAsync();
                else if (ViewModel.ShowsRecording && capture.TranscriptSaved && !capture.HasMessage)
                    await ViewModel.OpenLatestTranscriptCommand.ExecuteAsync(null);
                break;
        }
    }

    private void ShowPhase()
    {
        var capture = ViewModel.Capture;
        MicRow.IsVisible = capture.ShowsResume && capture.MicrophoneName is not null;
        OutputRow.IsVisible = capture.ShowsResume && capture.OutputName is not null;
        Microphone.Reset(capture.IsCapturing && MicRow.IsVisible);
        Output.Reset(capture.IsCapturing && OutputRow.IsVisible);
        if (capture.IsPreparingNew)
            _followLatest = true;
        Latest.IsVisible = !_followLatest && capture.ShowsResume;
        if (capture.ShowsSetup && Preparation.ScrollY > 0)
            _ = Preparation.ScrollToAsync(0, 0, false);
        if (capture.ShowsLive && LiveSummary.ScrollY > 0)
            _ = LiveSummary.ScrollToAsync(0, 0, false);
    }

    private void ResizeWorkspace(object? sender, EventArgs e)
    {
        // Landscape and the on-screen keyboard both reduce the available height.
        var shortWindow = Workspace.Height < 520;
        Brand.IsVisible = SessionsHeading.IsVisible = !shortWindow;
        Tabs.IsVisible = Workspace.Height >= 220;
        var sideBySide = shortWindow && Workspace.Width >= 600;
        Sessions.SetRow(NewRecording, sideBySide ? 1 : 3);
        Sessions.SetColumn(NewRecording, sideBySide ? 1 : 0);
        Sessions.ColumnSpacing = sideBySide ? 10 : 0;
        SetupFields.SetRow(Sources, sideBySide ? 0 : 1);
        SetupFields.SetColumn(Sources, sideBySide ? 1 : 0);
        SetupFields.ColumnDefinitions[1].Width = sideBySide ? GridLength.Star : 0;
        SetupFields.ColumnSpacing = sideBySide ? 20 : 0;
        SetupFields.RowSpacing = sideBySide ? 0 : 12;
        SourcesDivider.IsVisible = !sideBySide;
        StartActions.SetRow(StopFromSetup, sideBySide ? 1 : 0);
        StartActions.SetColumn(StopFromSetup, sideBySide ? 0 : 1);
        StopFromSetup.Margin = sideBySide ? new Thickness(0, 0, 8, 0) : new Thickness(0, 0, 0, 6);
        LiveActions.SetRow(Latest, sideBySide ? 2 : 0);
        LiveActions.SetColumn(Latest, sideBySide ? 0 : 2);
        LiveActions.SetRow(ChooseSources, sideBySide ? 2 : 1);
        LiveActions.SetColumn(ChooseSources, sideBySide ? 1 : 2);
        LiveActions.ColumnSpacing = sideBySide ? 8 : 0;
        LiveActions.RowSpacing = sideBySide ? 0 : 6;
    }

    private void ResizeReadingArea(object? sender, EventArgs e)
    {
        if (ReadingArea.Height <= 0)
            return;
        var wide = ReadingArea.Width >= 568;
        ReadingArea.SetRow(LiveSummary, wide ? 1 : 0);
        ReadingArea.SetColumn(PassagePanel, wide ? 1 : 0);
        ReadingArea.ColumnDefinitions[1].Width = wide ? new GridLength(1.3, GridUnitType.Star) : 0;
        ReadingArea.ColumnSpacing = wide ? 20 : 0;
        ReadingArea.RowSpacing = wide ? 0 : 10;
        LiveSummary.MaximumHeightRequest = ReadingArea.Height * (wide ? 1 : .6);
    }

    private static void FramedField(object? sender, EventArgs e)
    {
        // The surrounding border already marks the field, including in dark mode.
        if (sender is VisualElement { Handler.PlatformView: Android.Widget.TextView field })
            field.BackgroundTintList = Android.Content.Res.ColorStateList.ValueOf(Android.Graphics.Color.Transparent);
    }

    private async void OpenModelSettings(object? sender, EventArgs e) => await OpenSettingsAsync(ModelSettings);

    private async void OpenTransferSettings(object? sender, EventArgs e) => await OpenSettingsAsync(TransferSettings);

    private async void OpenUpdateSettings(object? sender, EventArgs e) => await OpenSettingsAsync(UpdateSettings);

    private async Task OpenSettingsAsync(Element section)
    {
        if (!ViewModel.NavigateCommand.CanExecute(WorkspaceSection.Settings))
            return;
        await ViewModel.NavigateCommand.ExecuteAsync(WorkspaceSection.Settings);
        if (!IsLoaded || !ViewModel.ShowsSettings)
            return;
        await Settings.ScrollToAsync(section, ScrollToPosition.Start, false);
    }

    protected override void OnPropertyChanged(string? propertyName = null)
    {
        base.OnPropertyChanged(propertyName);
        if (propertyName == nameof(BackgroundColor))
            MatchStatusBar();
    }

    private void MatchStatusBar()
    {
        // From Android 15 the page itself draws behind the transparent status bar.
        if (!OperatingSystem.IsAndroidVersionAtLeast(35) && BackgroundColor is { } color)
            Platform.CurrentActivity?.Window?.SetStatusBarColor(color.ToPlatform());
    }

    private void TranscriptScrolled(object? sender, ItemsViewScrolledEventArgs e)
    {
        // A visible last item may still have several lines below the viewport.
        // A layout pass after an insertion has zero delta and isn't a user scroll.
        if (e.VerticalDelta == 0 || Transcript.Handler?.PlatformView is not RecyclerView list)
            return;
        _followLatest = !list.CanScrollVertically(1);
        Latest.IsVisible = !_followLatest && ViewModel.Capture.ShowsResume;
    }

    private void TranscriptResized(object? sender, EventArgs e) => FollowLatest();

    private void ScrollToLatest(object? sender, EventArgs e)
    {
        _followLatest = true;
        Latest.IsVisible = false;
        FollowLatest();
    }

    private void FollowLatest()
    {
        if (!_followLatest || _scrollQueued || !ViewModel.ShowsRecording || !ViewModel.Capture.ShowsLive)
            return;
        // Wait for the adapter to receive all passages in the current speech window.
        _scrollQueued = Dispatcher.Dispatch(() =>
        {
            _scrollQueued = false;
            var count = ViewModel.Capture.Passages.Count;
            if (IsLoaded && _followLatest && count > 0 && ViewModel.ShowsRecording && Transcript.Height > 0)
                Transcript.ScrollTo(count - 1, position: ScrollToPosition.End, animate: false);
        });
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        MatchStatusBar();
        _ = ViewModel.Transfer.DeliverAsync();
        _ = ViewModel.Updates.CheckWhenActiveAsync();
        if (ViewModel.ShowsSessions)
            await ViewModel.ReloadSessionsAsync();
        await ViewModel.Capture.Model.CheckAsync();
    }

    protected override bool OnBackButtonPressed()
    {
        if (ViewModel.ShowsSessions)
            return base.OnBackButtonPressed();
        if (ViewModel.ShowsDetail && ViewModel.Detail.ShowsDocuments)
            ViewModel.Detail.OpenTranscriptCommand.Execute(null);
        else
            ViewModel.NavigateCommand.Execute(WorkspaceSection.Sessions);
        return true;
    }
}
