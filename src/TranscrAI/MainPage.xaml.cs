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
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (ViewModel.ShowsSessions)
            await ViewModel.ReloadSessionsAsync();
        await ViewModel.Capture.Model.CheckAsync();
    }

    private async void ScrollToLatest(object? sender, EventArgs e)
    {
        await LiveScroll.ScrollToAsync(0, Math.Max(0, LiveScroll.ContentSize.Height - LiveScroll.Height), animated: false);
    }
}
