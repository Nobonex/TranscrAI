using TranscrAI.ViewModels;

namespace TranscrAI;

public partial class MainPage : ContentPage
{
    internal WorkspaceViewModel ViewModel { get; }
    internal Views.WindowsTitleBar WorkspaceTitleBar { get; }

    public MainPage(WorkspaceViewModel viewModel)
    {
        InitializeComponent();
        ViewModel = viewModel;
        viewModel.InitializeWizard();
        BindingContext = viewModel;
        WorkspaceTitleBar = new Views.WindowsTitleBar(MenuColumn) { BindingContext = viewModel };
        // WinUI's ItemsRepeater cannot receive collection changes before its
        // template is loaded. A direct chat can load a session without opening the editor.
        viewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(WorkspaceViewModel.ShowsDetail) && viewModel.ShowsDetail)
                DetailView.BindingContext = viewModel.Detail;
        };
        RecordingChat.SourceSelected += number =>
        {
            if (!ViewModel.ShowsChat || !ViewModel.NavigateCommand.CanExecute(WorkspaceSection.SessionDetail))
                return;
            ViewModel.NavigateCommand.Execute(WorkspaceSection.SessionDetail);
            DetailView.ShowSource(number);
        };
        viewModel.Capture.PropertyChanged += async (_, args) =>
        {
            if (args.PropertyName == nameof(RecordingCaptureViewModel.HasOpenRecording))
                viewModel.RefreshRecordingShortcut();
            if (args.PropertyName == nameof(RecordingCaptureViewModel.Status) && Window is { } window)
                window.Title = viewModel.Capture.IsTeamsRecording
                    ? $"{viewModel.Capture.Status} · TranscrAI" : "TranscrAI";

            if (args.PropertyName == nameof(RecordingCaptureViewModel.Busy) &&
                !viewModel.Capture.Busy && viewModel.Capture.Phase == RecordingPhase.Finished && viewModel.ShowsSessions)
                await viewModel.ReloadSessionsAsync();
        };
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await ViewModel.Dictionary.LoadAsync();
        if (ViewModel.ShowsSessions)
            await ViewModel.ReloadSessionsAsync();
        if (!ViewModel.Models.HasProfile)
            await ViewModel.InitializeModelsAsync();
        else
            await ViewModel.Capture.Model.CheckAsync();
        if (Window is not null && !ViewModel.ShowsWizard)
            ViewModel.Teams.Start();
    }

    protected override void OnSizeAllocated(double width, double height)
    {
        base.OnSizeAllocated(width, height);
        if (MenuColumn is null || WorkspaceContent is null || width <= 0)
            return;

        var compact = width < 1160;
        MenuColumn.Width = compact ? 178 : 204;
        WorkspaceContent.Padding = new Thickness(compact ? 20 : 40, 24);
    }

    private async void ScrollToLatest(object? sender, EventArgs e)
    {
        await LiveScroll.ScrollToAsync(0, Math.Max(0, LiveScroll.ContentSize.Height - LiveScroll.Height), animated: false);
    }

    private void AlignMenuText(object? sender, EventArgs e)
    {
        if (sender is Button { Handler.PlatformView: Microsoft.UI.Xaml.Controls.Button native })
            native.HorizontalContentAlignment = Microsoft.UI.Xaml.HorizontalAlignment.Left;
    }
}
