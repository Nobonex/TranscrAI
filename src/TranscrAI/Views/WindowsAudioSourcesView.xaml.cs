namespace TranscrAI.Views;

public partial class WindowsAudioSourcesView : ContentView
{
    public WindowsAudioSourcesView() => InitializeComponent();

    public bool ShowHeading
    {
        get => Heading.IsVisible;
        set => Heading.IsVisible = value;
    }
}
