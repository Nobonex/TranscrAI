using TranscrAI.ViewModels;

namespace TranscrAI;

public partial class MainPage : ContentPage
{
    public MainPage(WorkspaceViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }
}
