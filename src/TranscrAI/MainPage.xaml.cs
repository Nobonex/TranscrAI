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

    protected override void OnSizeAllocated(double width, double height)
    {
        base.OnSizeAllocated(width, height);
        if (MenuColumn is null || WorkspaceContent is null || width <= 0)
            return;

        var compact = width < 1160;
        MenuColumn.Width = compact ? 200 : 224;
        WorkspaceContent.Padding = new Thickness(compact ? 32 : 56, 32);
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
