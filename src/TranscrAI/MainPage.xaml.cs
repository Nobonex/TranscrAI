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
    }
}
