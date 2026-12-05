using TranscrAI.Services;

namespace TranscrAI;

public partial class App : Application
{
    private readonly ThemePreferences _theme;
    private readonly IServiceProvider _services;

    public App(ThemePreferences theme, IServiceProvider services)
    {
        InitializeComponent();
        _theme = theme;
        _services = services;
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        UserAppTheme = _theme.SavedTheme;
        var page = _services.GetRequiredService<MainPage>();
        var window = new Window(page)
        {
            Title = "TranscrAI",
            Width = 1280,
            Height = 880,
            MinimumWidth = 860,
            MinimumHeight = 600
        };
        // AppWindow lets us defer closing until the active WAV headers are finalized.
        window.Created += (_, _) =>
        {
            if (window.Handler?.PlatformView is not Microsoft.UI.Xaml.Window native)
                return;

            var closingConfirmed = false;
            var confirming = false;
            native.AppWindow.Closing += async (_, args) =>
            {
                var capture = page.ViewModel.Capture;
                if (closingConfirmed || (!capture.HasOpenRecording && !capture.Busy))
                    return;

                args.Cancel = true;
                if (confirming || capture.Busy)
                    return;

                confirming = true;
                try
                {
                    if (!await page.DisplayAlertAsync("Opname stoppen?", "Stop de opname voordat je TranscrAI sluit.",
                            "Stoppen en sluiten", "Doorgaan"))
                        return;

                    await capture.StopForCloseAsync();
                    closingConfirmed = !capture.HasOpenRecording && !capture.Busy;
                    if (closingConfirmed)
                        native.Close();
                }
                finally
                {
                    confirming = false;
                }
            };
        };
        return window;
    }
}
