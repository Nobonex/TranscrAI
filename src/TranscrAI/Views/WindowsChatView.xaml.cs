using TranscrAI.Services;

namespace TranscrAI.Views;

public partial class WindowsChatView : ContentView
{
    internal event Action<RecordingSourceLink>? SourceSelected;

    public WindowsChatView() => InitializeComponent();

    private void OnSourceClicked(object? sender, EventArgs e)
    {
        if (sender is Button { BindingContext: RecordingSourceLink source })
            SourceSelected?.Invoke(source);
    }

    private async void OnConversationSizeChanged(object? sender, EventArgs e)
    {
        if (Conversation is { Height: > 0 } && BindingContext is ViewModels.RecordingChatViewModel { HasAnswers: true })
            await Conversation.ScrollToAsync(0, Math.Max(0, Conversation.ContentSize.Height - Conversation.Height), false);
    }
}
