using TranscrAI.ViewModels;

namespace TranscrAI;

public partial class MainPage : ContentPage
{
    internal WorkspaceViewModel ViewModel { get; }

    public AndroidUpdateViewModel Updates { get; }
    private bool _checkedForUpdates;

    public MainPage(WorkspaceViewModel viewModel, HttpClient http)
    {
        Updates = new AndroidUpdateViewModel(http, viewModel.Capture);
        InitializeComponent();
        ViewModel = viewModel;
        BindingContext = viewModel;
        viewModel.Capture.PropertyChanged += async (_, args) =>
        {
            if (args.PropertyName == nameof(RecordingCaptureViewModel.HasOpenRecording))
                viewModel.RefreshRecordingShortcut();
            if (args.PropertyName != nameof(RecordingCaptureViewModel.Busy) ||
                viewModel.Capture is not { Busy: false, Phase: RecordingPhase.Finished })
                return;
            if (viewModel.ShowsSessions)
                await viewModel.ReloadSessionsAsync();
            else if (viewModel.ShowsRecording && viewModel.Capture.TranscriptSaved && !viewModel.Capture.HasMessage)
                await viewModel.OpenLatestTranscriptCommand.ExecuteAsync(null);
        };
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (!_checkedForUpdates)
        {
            _checkedForUpdates = true;
            _ = Updates.CheckCommand.ExecuteAsync(null);
        }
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
