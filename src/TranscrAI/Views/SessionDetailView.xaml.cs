namespace TranscrAI.Views;

public partial class SessionDetailView : ContentView
{
    public SessionDetailView()
    {
        InitializeComponent();
#if ANDROID
        TranscriptLayout.Children.Remove(TranscriptMetadata);
        TranscriptPassages.Header = TranscriptMetadata;
        Grid.SetRow(TranscriptPassages, 0);
        Grid.SetRowSpan(TranscriptPassages, 2);
#endif
    }
}
