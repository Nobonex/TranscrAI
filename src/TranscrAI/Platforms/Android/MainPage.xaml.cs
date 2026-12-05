using TranscrAI.ViewModels;

namespace TranscrAI;

public partial class MainPage : ContentPage
{
    internal WorkspaceViewModel ViewModel { get; }

    public MainPage(WorkspaceViewModel viewModel)
    {
        InitializeComponent();
        ViewModel = viewModel;
        BindingContext = viewModel;
        viewModel.Capture.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(RecordingCaptureViewModel.HasOpenRecording))
                viewModel.RefreshRecordingShortcut();
            if (args.PropertyName == nameof(RecordingCaptureViewModel.Busy) &&
                viewModel.ShowsRecording && viewModel.Capture is { Busy: false, Phase: RecordingPhase.Finished, TranscriptSaved: true })
                viewModel.OpenLatestTranscriptCommand.Execute(null);
        };
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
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
